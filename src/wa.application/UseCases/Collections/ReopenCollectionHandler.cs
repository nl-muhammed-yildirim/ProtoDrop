using MediatR;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Correlation;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-028-03 (FR-028-4, AC-028-4, EC-028-4/5): re-opens a closed or past-due collection. Order: parse and check the optional new due date
/// (it must be in the future, otherwise the timer would flip the collection straight back), store (owner check + row lock + status reset),
/// then on an applied re-open the <c>collection.status_changed</c> event and <c>collection_status_changed</c> telemetry. No date clears the
/// old one, so the collection stays open (FR-028-5). An already open collection is a no-op that publishes nothing.
/// </summary>
/// <param name="store">Collection store that applies the re-open under a row lock.</param>
/// <param name="events">Publishes the status-changed event.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class ReopenCollectionHandler(ICollectionStore store, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<ReopenCollectionCommand, ReopenCollectionResult?>
{
    /// <summary>The <c>reason</c> carried by the status-changed event when the owner re-opens a collection.</summary>
    public const string ReopenedReason = "reopened";

    private readonly ICollectionStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="CollectionValidationException">The new due date is malformed or not in the future.</exception>
    public async Task<ReopenCollectionResult?> Handle(ReopenCollectionCommand request, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var newDue = CollectionDueAt.Parse(request.DueAt);
        // A re-open always ends in Open, so a date that would start the collection PastDue is refused (the timer would flip it straight back).
        if (CollectionLifecycle.InitialStatus(newDue, now) != CollectionStatus.Open)
            throw CollectionValidationException.ForDueAtNotFuture();

        var change = await _store.ReopenAsync(request.OwnerId, request.CollectionId, newDue, cancellationToken);
        if (change is null) return null;

        var result = new ReopenCollectionResult(request.CollectionId, CollectionStatus.Open, change.DueAtUtc);
        if (!CollectionLifecycle.CanReopen(change.From)) return result; // already Open: no-op, the second of two concurrent calls lands here

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.CollectionStatusChanged,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = GetCorrelationGuid(),
            PartitionKey = request.CollectionId.ToString("n"),
            Payload = new
            {
                collectionId = request.CollectionId,
                from = CollectionStatus.WireName(change.From),
                to = CollectionStatus.WireName(CollectionStatus.Open),
                reason = ReopenedReason
            }
        }, cancellationToken);

        _telemetry.LogEvent(TelemetryEvents.CollectionStatusChanged);
        return result;
    }

    /// <summary>Derives the correlation Guid from the W3C trace-id; falls back to a fresh Guid outside a request (same as SetEntryStatusHandler).</summary>
    private static Guid GetCorrelationGuid()
    {
        var traceId = CorrelationContext.CurrentRequest?.TraceId;
        if (traceId is not null && traceId.Length == 32)
        {
            var hex = traceId.Replace("-", "");
            if (hex.Length == 32 && hex.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return new Guid(hex);
        }
        return Guid.NewGuid();
    }
}
