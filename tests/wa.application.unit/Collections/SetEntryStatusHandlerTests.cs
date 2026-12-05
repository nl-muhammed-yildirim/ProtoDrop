using System.Text.Json;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.unit.Telemetry;
using wa.domain;
using wa.domain.Collections;

namespace wa.application.unit.Collections;

/// <summary>US-027-03: FR-027-3 status change — event + telemetry only on Apply, Done terminal, ownership miss.</summary>
public class SetEntryStatusHandlerTests
{
    private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("unit-test-key");
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid CollectionId = Guid.NewGuid();
    private static readonly Guid EntryId = Guid.NewGuid();

    [Fact]
    public async Task Apply_PublishesStatusChanged_ExactPayload_AndLogsOnce()
    {
        var f = new Fixture(new EntryStatusChange(CollectionEntryStatus.Received, EntryStatusDecision.Apply));

        var r = await f.Run("declined");

        Assert.Equal(new SetEntryStatusResult(EntryId, CollectionEntryStatus.Declined), r);
        Assert.Equal(CollectionEntryStatus.Declined, f.Store.To);
        Assert.Equal(Now.UtcDateTime, f.Store.NowUtc);
        var env = Assert.Single(f.Events.Published);
        Assert.Equal(EventType.CollectionEntryStatusChanged, env.Type);
        Assert.Equal(EntryId.ToString("n"), env.PartitionKey);
        Assert.Equal(Now.UtcDateTime, env.OccurredAtUtc);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        Assert.Equal(["collectionId", "entryId", "from", "to"], doc.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("received", doc.RootElement.GetProperty("from").GetString());
        Assert.Equal("declined", doc.RootElement.GetProperty("to").GetString());
        Assert.Equal("collection_status_changed", Assert.Single(f.Logger.Entries).RenderedText);
    }

    [Fact]
    public async Task Apply_ToDone_ReturnsDone()
    {
        var f = new Fixture(new EntryStatusChange(CollectionEntryStatus.Accepted, EntryStatusDecision.Apply));

        var r = await f.Run("done");

        Assert.Equal(CollectionEntryStatus.Done, r!.Status);
        Assert.Single(f.Events.Published);
    }

    [Fact]
    public async Task NoOp_NoEventNoTelemetry_ReturnsCurrent()
    {
        var f = new Fixture(new EntryStatusChange(CollectionEntryStatus.Accepted, EntryStatusDecision.NoOp));

        var r = await f.Run("accepted");

        Assert.Equal(CollectionEntryStatus.Accepted, r!.Status);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Fact]
    public async Task Rejected_ThrowsFieldStatus_NoEvent()
    {
        var f = new Fixture(new EntryStatusChange(CollectionEntryStatus.Done, EntryStatusDecision.Rejected));

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run("accepted"));

        Assert.Equal("status", ex.Field);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Theory]
    [InlineData("received")]
    [InlineData("Done")]
    [InlineData(null)]
    [InlineData("x")]
    public async Task InvalidTarget_ThrowsBeforeStore(string? status)
    {
        var f = new Fixture(new EntryStatusChange(CollectionEntryStatus.Received, EntryStatusDecision.Apply));

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(status));

        Assert.Equal("status", ex.Field);
        Assert.Equal(0, f.Store.Calls);
    }

    [Fact]
    public async Task NotOwned_ReturnsNull_NoEvent()
    {
        var f = new Fixture(null);

        var r = await f.Run("done");

        Assert.Null(r);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    private sealed class Fixture(EntryStatusChange? change)
    {
        public StubStore Store { get; } = new(change);
        public RecordingPublisher Events { get; } = new();
        public RecordingLogger Logger { get; } = new();

        public Task<SetEntryStatusResult?> Run(string? status) =>
            new SetEntryStatusHandler(Store, Events, new WaTelemetryReporter(Logger, Key), new ManualTimeProvider(Now))
                .Handle(new SetEntryStatusCommand(Owner, CollectionId, EntryId, status), CancellationToken.None);
    }

    private sealed class StubStore(EntryStatusChange? change) : ICollectionEntryStore
    {
        public int Calls { get; private set; }
        public byte To { get; private set; }
        public DateTime NowUtc { get; private set; }

        public Task<ListEntriesResult?> ListOwnedAsync(Guid ownerId, Guid collectionId, string? term, byte? status, int? afterRank, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<EntryStatusChange?> SetStatusAsync(Guid ownerId, Guid collectionId, Guid entryId, byte to, DateTime nowUtc, CancellationToken ct)
        {
            Calls++;
            To = to;
            NowUtc = nowUtc;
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
