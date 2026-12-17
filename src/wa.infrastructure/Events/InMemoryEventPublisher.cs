using System.Collections.Concurrent;
using System.Text.Json;
using wa.application.Ports;
using wa.domain;

namespace wa.infrastructure.Events;

/// <summary>
/// In-memory test double for <see cref="IEventPublisher"/> (T-054-05). Same contract as <see cref="SbEventPublisher"/>, same TA-5.2
/// serialized shape, and the same dedup-by-eventId behavior (publishing the same EventId twice yields one stored record — mirror of
/// broker-level MessageId dedup). Supports per-topic read-back so tests do publish → consume round-trips without a live broker (AC-054-4).
/// Expired entries are purged via an injectable clock — no unbounded growth, no real waits in tests.
/// This is a test double, not a second implementation: production code never branches on "is this the fake?" — DI picks the adapter (TA-0.2 rule 7).
/// </summary>
/// <param name="ttl">How long a stored envelope is kept before it is purged.</param>
/// <param name="clock">Time source (injected so tests can age entries without waiting).</param>
public sealed class InMemoryEventPublisher(TimeSpan ttl, Func<DateTimeOffset> clock) : IEventPublisher, IOutboxRelay
{
    private const string TopicName = "core";

    private readonly ConcurrentDictionary<Guid, StoredEnvelope> _store = new();

    /// <summary>DI constructor (TA-0.2 rule 7): uses the real clock and keeps envelopes for 30 minutes, a process-lifetime stand-in for the broker's topic retention.</summary>
    public InMemoryEventPublisher() : this(TimeSpan.FromMinutes(30), TimeProvider.System.GetUtcNow) { }
    /// <inheritdoc cref="IEventPublisher.PublishAsync"/> Dedup: a second publish of the same EventId is a no-op (one stored record, no double side effect).
    /// Note: synchronous body — <paramref name="cancellationToken"/> is accepted for interface parity but not observed; concurrent first-publish race on the same EventId is benign for this test double.
    public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(envelope); // exact TA-5.2 byte shape — single source of truth (same as SbEventPublisher).
        var now = clock();

        if (_store.ContainsKey(envelope.EventId))
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true }); // already recorded — dedup.

        _store[envelope.EventId] = new StoredEnvelope(json, TopicName, now);
        PurgeExpired(now);
        return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
    }

    /// <summary>Nothing to relay: this double has no broker and no outbox table (the local fallback; send outbox rows simply stay unpublished there, harmlessly).</summary>
    /// <param name="nowUtc">Ignored.</param>
    /// <param name="cancellationToken">Ignored.</param>
    /// <returns>Always zero.</returns>
    public Task<int> RelayAsync(DateTime nowUtc, CancellationToken cancellationToken) => Task.FromResult(0);

    /// <summary>Returns the stored envelopes of a topic in publish order, so tests can do publish and consume round trips without a broker (AC-054-4).</summary>
    /// <param name="topic">Topic name; only <c>core</c> is used.</param>
    /// <returns>The non-expired envelopes of the topic, oldest first.</returns>
    public IReadOnlyList<StoredEnvelope> GetByTopic(string topic)
    {
        PurgeExpired(clock());
        return _store.Values.Where(e => e.Topic == topic).OrderBy(e => e.StoredAtUtc).ToList();
    }

    private void PurgeExpired(DateTimeOffset now)
    {
        foreach (var entry in _store)
            if (now - entry.Value.StoredAtUtc >= ttl)
                _store.TryRemove(entry.Key, out _);
    }

    /// <summary>A single stored event: its exact serialized TA-5.2 envelope + metadata for read-back and TTL checks.</summary>
    /// <param name="Json">The exact serialized TA-5.2 envelope.</param>
    /// <param name="Topic">Topic the envelope was published to.</param>
    /// <param name="StoredAtUtc">Time the envelope was stored; used for ordering and expiry.</param>
    public sealed record StoredEnvelope(string Json, string Topic, DateTimeOffset StoredAtUtc);
}
