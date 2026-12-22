using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Testcontainers.MsSql;
using wa.domain;
using wa.infrastructure.Events;
using wa.infrastructure.Persistence;

namespace wa.api.integration.Events;

/// <summary>
/// T-054-06 group 2 (T-006b, EC-054-1): outbox write-on-change + idempotent retry — fakes only (no live broker).
/// The in-memory fake mirrors broker-level MessageId dedup; the real-SQL half pins that a failed publish leaves the row
/// unpublished and that no duplicate row is possible: PK = EventId, and a second publish of the same envelope reuses the row (TA-4.1.7).
/// </summary>
public class OutboxRetryTests : IAsyncLifetime
{
    private readonly SharedMsSql _sql = new();
    private WaDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _sql.StartAsync();

        // SharedMsSql gives this fact an empty database on the shared server; migrations create the schema (and seeds) there, DisposeAsync drops it.
        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>()
            .UseSqlServer(_sql.GetConnectionString())
            .Options);
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
    }

    // ---- Idempotent retry: same eventId twice → one stored message, no double side effect (MessageId dedup) ----

    [Fact]
    public async Task RePublish_SameEventId_LeavesExactlyOneStoredEnvelopeWithExactJson()
    {
        var publisher = new InMemoryEventPublisher(); // fake is the broker stand-in — same contract as SbEventPublisher
        var envelope = CreateEnvelope();

        var first = await publisher.PublishAsync(envelope, CancellationToken.None);
        var second = await publisher.PublishAsync(envelope, CancellationToken.None);

        Assert.True(first.IsPublished);
        Assert.True(second.IsPublished); // dedup: the retry is a no-op side effect-wise
        Assert.Equal(JsonSerializer.Serialize(envelope), Assert.Single(publisher.GetByTopic("core")).Json);
    }

    private static EventEnvelope CreateEnvelope() => new()
    {
        EventId = Guid.NewGuid(),
        Type = EventType.TransferCreated,
        Version = 1,
        OccurredAtUtc = DateTime.UtcNow,
        CorrelationId = Guid.NewGuid(),
        PartitionKey = "transfer:22222222",
        Payload = new { from = "a@b.com", to = "c@d.com" }
    };

    // ---- EC-054-1: failed publish leaves the row unpublished; PK on EventId makes a duplicate message impossible ----

    [Fact]
    public async Task FailedPublish_LeavesRowUnpublished_And_SameEventIdReusesTheRow()
    {
        var connString = _db.Database.GetConnectionString();
        // Empty configuration: no Wa:ServiceBus:ConnectionString → ServiceBusClient ctor throws inside the adapter's try.
        var publisher = new SbEventPublisher(
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SbEventPublisher>.Instance,
            new AppDbContextFactory(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options), TimeProvider.System);
        var envelope = CreateEnvelope();

        // First publish: row committed via the change tracker, broker unreachable → stays unpublished.
        var result = await publisher.PublishAsync(envelope, CancellationToken.None);

        Assert.False(result.IsPublished);
        var row = await _db.Set<DomainEvent>().FirstAsync(e => e.EventId == envelope.EventId);
        Assert.False(row.IsPublished);
        Assert.Equal(JsonSerializer.Serialize(envelope), row.EnvelopeJson); // byte-exact TA-5.2 — re-publish source

        // Re-publish of the same eventId reuses the row: no throw, still one row, still unpublished (broker still unreachable).
        var again = await publisher.PublishAsync(envelope, CancellationToken.None);
        Assert.False(again.IsPublished);
        Assert.Equal(1, await _db.Set<DomainEvent>().CountAsync(e => e.EventId == envelope.EventId));
        Assert.False((await _db.Set<DomainEvent>().AsNoTracking().FirstAsync(e => e.EventId == envelope.EventId)).IsPublished);
    }

    // ---- TA-4.1.7 (#863): a use-case transaction already wrote the row; publish reuses it, the relay re-sends stale ones ----

    [Fact]
    public async Task Publish_RowWrittenByUseCase_IsReusedNotInsertedTwice()
    {
        var envelope = CreateEnvelope();
        _db.Set<DomainEvent>().Add(DomainEvent.FromEnvelope(envelope, DateTime.UtcNow));
        await _db.SaveChangesAsync();
        var publisher = NewEmptyConfigPublisher(new RecordingLogger());

        var result = await publisher.PublishAsync(envelope, CancellationToken.None);

        Assert.False(result.IsPublished); // broker unreachable in this test
        Assert.Equal(1, await _db.Set<DomainEvent>().AsNoTracking().CountAsync(e => e.EventId == envelope.EventId));
    }

    [Fact]
    public async Task Relay_BrokerUnreachable_ReturnsZero_RowStaysUnpublished()
    {
        var envelope = CreateEnvelope();
        var now = DateTime.UtcNow;
        _db.Set<DomainEvent>().Add(DomainEvent.FromEnvelope(envelope, now.AddMinutes(-5)));
        await _db.SaveChangesAsync();
        var logger = new RecordingLogger();

        var relayed = await NewEmptyConfigPublisher(logger).RelayAsync(now, CancellationToken.None);

        Assert.Equal(0, relayed);
        Assert.Equal(1, logger.Errors); // the row was in the window, so the relay tried the broker and logged the failure
        Assert.False((await _db.Set<DomainEvent>().AsNoTracking().FirstAsync(e => e.EventId == envelope.EventId)).IsPublished);
    }

    [Fact]
    public async Task Relay_NoRowInWindow_ReturnsZeroWithoutConnecting()
    {
        var now = DateTime.UtcNow;
        _db.Set<DomainEvent>().Add(DomainEvent.FromEnvelope(CreateEnvelope(), now.AddSeconds(-30))); // too young: may still be in flight
        _db.Set<DomainEvent>().Add(DomainEvent.FromEnvelope(CreateEnvelope(), now.AddHours(-25))); // beyond the horizon
        await _db.SaveChangesAsync();
        var logger = new RecordingLogger();

        var relayed = await NewEmptyConfigPublisher(logger).RelayAsync(now, CancellationToken.None);

        Assert.Equal(0, relayed);
        Assert.Equal(0, logger.Errors); // an empty batch returns before any connection attempt
    }

    private SbEventPublisher NewEmptyConfigPublisher(ILogger<SbEventPublisher> logger) => new(
        new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
        logger,
        new AppDbContextFactory(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(_db.Database.GetConnectionString()).Options), TimeProvider.System);

    private sealed class RecordingLogger : ILogger<SbEventPublisher>
    {
        public int Errors { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error) Errors++;
        }
    }
}
