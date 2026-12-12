using System.Text.Json;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>US-028-03: FR-028-4 re-open — event + telemetry only when applied, date rules, ownership miss.</summary>
public class ReopenCollectionHandlerTests
{
    private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("unit-test-key");
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid CollectionId = Guid.NewGuid();

    [Fact]
    public async Task Closed_NoDate_ClearsDue_PublishesExactPayload_AndLogsOnce()
    {
        var f = new Fixture(new CollectionReopening(CollectionStatus.Closed, null));

        var r = await f.Run(null);

        Assert.Equal(new ReopenCollectionResult(CollectionId, CollectionStatus.Open, null), r);
        Assert.Equal(1, f.Store.Calls);
        Assert.Null(f.Store.NewDue);
        var env = Assert.Single(f.Events.Published);
        Assert.Equal(EventType.CollectionStatusChanged, env.Type);
        Assert.Equal(CollectionId.ToString("n"), env.PartitionKey);
        Assert.Equal(Now.UtcDateTime, env.OccurredAtUtc);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        Assert.Equal(["collectionId", "from", "reason", "to"], doc.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("closed", doc.RootElement.GetProperty("from").GetString());
        Assert.Equal("open", doc.RootElement.GetProperty("to").GetString());
        Assert.Equal("reopened", doc.RootElement.GetProperty("reason").GetString());
        Assert.Equal("collection_status_changed", Assert.Single(f.Logger.Entries).RenderedText);
    }

    [Fact]
    public async Task PastDue_FutureDate_Reopens()
    {
        var due = Now.UtcDateTime.AddDays(2);
        var f = new Fixture(new CollectionReopening(CollectionStatus.PastDue, due));

        var r = await f.Run("2026-12-14T12:00:00Z");

        Assert.Equal(due, r!.DueAtUtc);
        Assert.Equal(due, f.Store.NewDue);
        var env = Assert.Single(f.Events.Published);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        Assert.Equal("pastDue", doc.RootElement.GetProperty("from").GetString());
    }

    [Fact]
    public async Task AlreadyOpen_NoEventNoTelemetry_ReturnsStoredState()
    {
        var stored = Now.UtcDateTime.AddDays(5);
        var f = new Fixture(new CollectionReopening(CollectionStatus.Open, stored));

        var r = await f.Run(null);

        Assert.Equal(new ReopenCollectionResult(CollectionId, CollectionStatus.Open, stored), r);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Theory]
    [InlineData("2026-12-12T12:00:00Z")]
    [InlineData("2026-12-11T12:00:00Z")]
    public async Task DateNotInFuture_Validation_StoreNotCalled(string dueAt)
    {
        var f = new Fixture(new CollectionReopening(CollectionStatus.Closed, null));

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(dueAt));

        Assert.Equal("dueAt", ex.Field);
        Assert.Equal(0, f.Store.Calls);
        Assert.Empty(f.Events.Published);
    }

    [Fact]
    public async Task MalformedDate_Validation_StoreNotCalled()
    {
        var f = new Fixture(new CollectionReopening(CollectionStatus.Closed, null));

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run("not-a-date"));

        Assert.Equal("dueAt", ex.Field);
        Assert.Equal(0, f.Store.Calls);
    }

    [Theory]
    [InlineData("9999-12-31T22:59:59.999Z")]
    [InlineData("9999-12-31T23:59:59-05:00")]
    [InlineData("9999-12-31T23:59:59.9999999Z")]
    public async Task DueWhoseGraceOverflows_Validation_StoreNotCalled_NoEvent(string dueAt)
    {
        var f = new Fixture(new CollectionReopening(CollectionStatus.Closed, null));

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(dueAt));

        Assert.Equal("dueAt", ex.Field);
        Assert.Equal(0, f.Store.Calls);
        Assert.Empty(f.Events.Published);
    }

    [Fact]
    public async Task LastRepresentableDue_Reopens()
    {
        var f = new Fixture(new CollectionReopening(CollectionStatus.Closed, null));
        var due = wa.domain.Collections.CollectionLifecycle.LatestDueAtUtc;

        await f.Run(due.ToString("O"));

        Assert.Equal(due, f.Store.NewDue);
    }

    [Fact]
    public async Task NotOwned_ReturnsNull_NoEvent()
    {
        var f = new Fixture(null);

        var r = await f.Run(null);

        Assert.Null(r);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    private sealed class Fixture(CollectionReopening? change)
    {
        public StubStore Store { get; } = new(change);
        public RecordingPublisher Events { get; } = new();
        public RecordingLogger Logger { get; } = new();

        public Task<ReopenCollectionResult?> Run(string? dueAt) =>
            new ReopenCollectionHandler(Store, Events, new WaTelemetryReporter(Logger, Key), new ManualTimeProvider(Now))
                .Handle(new ReopenCollectionCommand(Owner, CollectionId, dueAt), CancellationToken.None);
    }

    private sealed class StubStore(CollectionReopening? change) : ICollectionStore
    {
        public int Calls { get; private set; }
        public DateTime? NewDue { get; private set; }

        public Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();

        public Task AddAsync(Collection collection, CancellationToken ct) => throw new NotSupportedException();

        public Task<Collection?> FindByLinkIdAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();

        public Task<CollectionReopening?> ReopenAsync(Guid ownerId, Guid collectionId, DateTime? newDueAtUtc, CancellationToken ct)
        {
            Calls++;
            NewDue = newDueAtUtc;
            return Task.FromResult(change);
        }
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
