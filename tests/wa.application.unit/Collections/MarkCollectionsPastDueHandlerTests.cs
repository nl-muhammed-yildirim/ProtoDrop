using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>US-028-01 (FR-028-1/6, AC-028-1, AC-028-5, EC-028-2): f-expire collection-due sub-step.</summary>
public class MarkCollectionsPastDueHandlerTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 7, 30, DateTimeKind.Utc);

    private readonly StubCollectionDueStore _store = new();
    private readonly StubEventPublisher _publisher = new();
    private readonly RecordingLogger _telemetryLog = new();
    private readonly MarkCollectionsPastDueHandler _handler;

    public MarkCollectionsPastDueHandlerTests() =>
        _handler = new MarkCollectionsPastDueHandler(_store, _publisher,
            new wa.application.Telemetry.WaTelemetryReporter(_telemetryLog, System.Text.Encoding.UTF8.GetBytes("unit-test-key")),
            NullLogger<MarkCollectionsPastDueHandler>.Instance, TimeProvider.System);

    private void Due(params Guid[] ids)
    {
        _store.Batches.Add(ids.ToList());
        foreach (var id in ids) _store.Flippable.Add(id);
    }

    private void GraceOver(params Guid[] ids)
    {
        _store.CloseBatches.Add(ids.ToList());
        foreach (var id in ids) _store.Closable.Add(id);
    }

    [Fact]
    public async Task Run_DueCollection_FlipsAndPublishesOneStatusChanged()
    {
        var id = Guid.NewGuid();
        Due(id);

        var count = await _handler.RunAsync(Now, CancellationToken.None);

        Assert.Equal(1, count.PastDue);
        Assert.Equal(0, count.Closed);
        var env = Assert.Single(_publisher.Published);
        Assert.Equal(EventType.CollectionStatusChanged, env.Type);
        Assert.Equal(1, env.Version);
        Assert.Equal(id.ToString("n"), env.PartitionKey);
        Assert.Equal(Now, env.OccurredAtUtc);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        var root = doc.RootElement;
        Assert.Equal(["collectionId", "from", "to", "reason"], root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(id, root.GetProperty("collectionId").GetGuid());
        Assert.Equal("open", root.GetProperty("from").GetString());
        Assert.Equal("pastDue", root.GetProperty("to").GetString());
        Assert.Equal("due_reached", root.GetProperty("reason").GetString());
        Assert.Equal("collection_status_changed", Assert.Single(_telemetryLog.Entries).RenderedText);
    }

    [Fact]
    public async Task Run_GraceOver_ClosesAndPublishesOneStatusChanged()
    {
        var id = Guid.NewGuid();
        GraceOver(id);

        var count = await _handler.RunAsync(Now, CancellationToken.None);

        Assert.Equal(new CollectionDueCounts(0, 1), count);
        var env = Assert.Single(_publisher.Published);
        Assert.Equal(EventType.CollectionStatusChanged, env.Type);
        Assert.Equal(id.ToString("n"), env.PartitionKey);
        Assert.Equal(Now, env.OccurredAtUtc);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        var root = doc.RootElement;
        Assert.Equal(["collectionId", "from", "to", "reason"], root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(id, root.GetProperty("collectionId").GetGuid());
        Assert.Equal("pastDue", root.GetProperty("from").GetString());
        Assert.Equal("closed", root.GetProperty("to").GetString());
        Assert.Equal("grace_ended", root.GetProperty("reason").GetString());
        Assert.Equal("collection_status_changed", Assert.Single(_telemetryLog.Entries).RenderedText);
    }

    [Fact]
    public async Task Run_DueAndGraceBothPassed_TwoEventsInOrder()
    {
        var id = Guid.NewGuid();
        Due(id);
        GraceOver(id);

        var count = await _handler.RunAsync(Now, CancellationToken.None);

        Assert.Equal(new CollectionDueCounts(1, 1), count);
        var tos = _publisher.Published.Select(e =>
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(e.Payload));
            return doc.RootElement.GetProperty("to").GetString()!;
        }).ToArray();
        Assert.Equal(["pastDue", "closed"], tos);
        Assert.Equal(2, _telemetryLog.Entries.Count);
    }

    [Fact]
    public async Task Run_CloseLostToReopen_NoPublish()
    {
        var id = Guid.NewGuid();
        GraceOver(id);
        _store.Closable.Remove(id); // the owner re-opened it between scan and update

        Assert.Equal(new CollectionDueCounts(0, 0), await _handler.RunAsync(Now, CancellationToken.None));
        Assert.Empty(_publisher.Published);
        Assert.Empty(_telemetryLog.Entries);
    }

    [Fact]
    public async Task Run_ClaimLost_ReturnsZero_NoPublish()
    {
        _store.ClaimResult = false;
        Due(Guid.NewGuid());

        Assert.Equal(new CollectionDueCounts(0, 0), await _handler.RunAsync(Now, CancellationToken.None));
        Assert.Empty(_publisher.Published);
        Assert.False(_store.ClaimCompleted);
        Assert.Equal(0, _store.CloseGetCalls);
    }

    [Fact]
    public async Task Run_RowAlreadyFlipped_NoPublish()
    {
        var id = Guid.NewGuid();
        Due(id);
        _store.Flippable.Remove(id); // another host or a re-open got there first

        Assert.Equal(new CollectionDueCounts(0, 0), await _handler.RunAsync(Now, CancellationToken.None));
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Run_ZeroFlipsInBatch_StopsLoop()
    {
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        Due(ids);
        foreach (var id in ids) _store.Flippable.Remove(id);
        Due(Guid.NewGuid()); // would be reached only if the loop did not stop

        await _handler.RunAsync(Now, CancellationToken.None);

        Assert.Equal(1, _store.GetCalls);
    }

    [Fact]
    public async Task Run_CompletesClaim_EvenWhenPublishThrows()
    {
        Due(Guid.NewGuid());
        _publisher.Throw = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.RunAsync(Now, CancellationToken.None));

        Assert.True(_store.ClaimCompleted);
    }

    [Fact]
    public async Task Run_ClaimWindowIsTruncatedTo15Min_LockNowPlus10Min()
    {
        await _handler.RunAsync(Now, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), _store.ClaimWindow);
        Assert.Equal(Now.AddMinutes(10), _store.ClaimLockUntil);
    }

    // ---- Stubs ----

    private sealed class StubCollectionDueStore : ICollectionDueStore
    {
        public bool ClaimResult { get; set; } = true;
        public bool ClaimCompleted { get; private set; }
        public DateTime? ClaimWindow { get; private set; }
        public DateTime? ClaimLockUntil { get; private set; }
        public int GetCalls { get; private set; }
        public List<List<Guid>> Batches { get; } = [];
        public HashSet<Guid> Flippable { get; } = [];
        public int CloseGetCalls { get; private set; }
        public List<List<Guid>> CloseBatches { get; } = [];
        public HashSet<Guid> Closable { get; } = [];

        public Task<bool> TryClaimAsync(DateTime runWindowStartUtc, DateTime lockUntilUtc, CancellationToken ct)
        {
            ClaimWindow = runWindowStartUtc;
            ClaimLockUntil = lockUntilUtc;
            return Task.FromResult(ClaimResult);
        }

        public Task<IReadOnlyList<Guid>> GetPastDueBatchAsync(DateTime nowUtc, int batchSize, CancellationToken ct)
        {
            var i = GetCalls++;
            return Task.FromResult<IReadOnlyList<Guid>>(i < Batches.Count ? Batches[i] : []);
        }

        public Task<bool> TryMarkPastDueAsync(Guid collectionId, DateTime nowUtc, CancellationToken ct) =>
            Task.FromResult(Flippable.Contains(collectionId));

        public Task<IReadOnlyList<Guid>> GetGraceOverBatchAsync(DateTime nowUtc, int batchSize, CancellationToken ct)
        {
            var i = CloseGetCalls++;
            return Task.FromResult<IReadOnlyList<Guid>>(i < CloseBatches.Count ? CloseBatches[i] : []);
        }

        public Task<bool> TryCloseAsync(Guid collectionId, DateTime nowUtc, CancellationToken ct) =>
            Task.FromResult(Closable.Contains(collectionId));

        public Task CompleteClaimAsync(DateTime runWindowStartUtc, DateTime finishedAtUtc, CancellationToken ct)
        {
            ClaimCompleted = true;
            return Task.CompletedTask;
        }
    }

    private sealed class StubEventPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];
        public bool Throw { get; set; }

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            if (Throw) throw new InvalidOperationException("broker down");
            Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
