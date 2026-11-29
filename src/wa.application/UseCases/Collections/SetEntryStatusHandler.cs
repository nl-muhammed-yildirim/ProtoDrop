using MediatR;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Correlation;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-027-03 (FR-027-3, EC-027-3): sets a submission's status. Order: parse target, store (owner check + row lock + rule),
/// then on Apply the <c>collection.entry.status_changed</c> event and <c>collection_status_changed</c> telemetry. A no-op publishes nothing.
/// </summary>
/// <param name="store">Owner-side entry store.</param>
/// <param name="events">Publishes the status-changed event.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class SetEntryStatusHandler(ICollectionEntryStore store, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<SetEntryStatusCommand, SetEntryStatusResult?>
{
    private readonly ICollectionEntryStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="CollectionValidationException">The target is not allowed, or the entry is already done.</exception>
    public async Task<SetEntryStatusResult?> Handle(SetEntryStatusCommand request, CancellationToken cancellationToken)
    {
        if (!EntryStatusRules.TryParseTarget(request.Status, out var target))
            throw CollectionValidationException.ForEntryStatusInvalid();

        var now = _time.GetUtcNow().UtcDateTime;
        var change = await _store.SetStatusAsync(request.OwnerId, request.CollectionId, request.EntryId, target, now, cancellationToken);
        if (change is null) return null;

        if (change.Decision == EntryStatusDecision.Rejected)
            throw CollectionValidationException.ForEntryDone();
        if (change.Decision == EntryStatusDecision.NoOp)
            return new SetEntryStatusResult(request.EntryId, change.From);

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.CollectionEntryStatusChanged,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = GetCorrelationGuid(),
            PartitionKey = request.EntryId.ToString("n"),
            Payload = new
            {
                collectionId = request.CollectionId,
                entryId = request.EntryId,
                from = EntryStatusRules.WireName(change.From),
                to = EntryStatusRules.WireName(target)
            }
        }, cancellationToken);

        _telemetry.LogEvent(TelemetryEvents.CollectionStatusChanged);

        return new SetEntryStatusResult(request.EntryId, target);
    }

    /// <summary>Derives the correlation Guid from the W3C trace-id; falls back to a fresh Guid outside a request (same as CreateCollectionHandler).</summary>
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
