using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-028-01 (FR-028-1/5/6, AC-028-1/5, EC-028-2): f-expire collection-due sub-step. Flips due Open collections to PastDue and
/// (US-028-03, FR-028-3, AC-028-3) closes PastDue collections at the grace end; each flip emits collection.status_changed and the
/// collection_status_changed telemetry event. Claimed per 15-min window via JobRun (JobKey "collection-due", TA-6.1/6.3); the per-row
/// conditional UPDATE is the second guard. The scan is stateless, so a missed run is caught by the next.
/// </summary>
/// <param name="store">Store that claims the window and flips due collections to PastDue and to Closed.</param>
/// <param name="eventPublisher">Publishes the <c>collection.status_changed</c> event for each flipped collection.</param>
/// <param name="telemetry">Closed-set telemetry exit; one <c>collection_status_changed</c> per flip.</param>
/// <param name="logger">Logger for diagnostics (never logs addresses).</param>
/// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
public sealed partial class MarkCollectionsPastDueHandler(
    ICollectionDueStore store,
    IEventPublisher eventPublisher,
    WaTelemetryReporter telemetry,
    ILogger<MarkCollectionsPastDueHandler> logger,
    TimeProvider timeProvider)
{
    /// <summary>The <c>reason</c> carried by the status-changed event when the timer flips a collection.</summary>
    public const string DueReachedReason = "due_reached";

    /// <summary>The <c>reason</c> carried by the status-changed event when the timer closes a collection at the grace end (US-028-03).</summary>
    public const string GraceEndedReason = "grace_ended";

    private const int BatchSize = 500; // TA-6.3 architecture constant, not a plan limit

    private readonly ICollectionDueStore _store = store;
    private readonly IEventPublisher _eventPublisher = eventPublisher;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly ILogger<MarkCollectionsPastDueHandler> _logger = logger;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <summary>Run the sub-step: first Open → PastDue, then PastDue → Closed (EC-028-2). Both counts are zero when the claim was lost or nothing was due.</summary>
    /// <param name="nowUtc">Current UTC time; defines the 15-minute claim window and which collections are due or past their grace.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of collections flipped to PastDue and to Closed; both zero when the claim was lost or nothing was due.</returns>
    public async Task<CollectionDueCounts> RunAsync(DateTime nowUtc, CancellationToken ct)
    {
        var runWindowStart = ExpireTransfersHandler.TruncateTo15Min(nowUtc);
        if (!await _store.TryClaimAsync(runWindowStart, nowUtc.AddMinutes(10), ct))
            return new CollectionDueCounts(0, 0);

        try
        {
            // Order matters (EC-028-2): after an outage past due and grace end, a collection passes through both transitions in this one run.
            var pastDue = await SweepAsync(_store.GetPastDueBatchAsync, _store.TryMarkPastDueAsync,
                CollectionStatus.Open, CollectionStatus.PastDue, DueReachedReason, nowUtc, ct);
            var closed = await SweepAsync(_store.GetGraceOverBatchAsync, _store.TryCloseAsync,
                CollectionStatus.PastDue, CollectionStatus.Closed, GraceEndedReason, nowUtc, ct);

            LogSwept(_logger, pastDue, closed);
            return new CollectionDueCounts(pastDue, closed);
        }
        finally
        {
            await _store.CompleteClaimAsync(runWindowStart, _timeProvider.GetUtcNow().UtcDateTime, ct);
        }
    }

    private async Task<int> SweepAsync(
        Func<DateTime, int, CancellationToken, Task<IReadOnlyList<Guid>>> nextBatch,
        Func<Guid, DateTime, CancellationToken, Task<bool>> tryFlip,
        byte from, byte to, string reason, DateTime nowUtc, CancellationToken ct)
    {
        var total = 0;
        while (true)
        {
            var batch = await nextBatch(nowUtc, BatchSize, ct);
            if (batch.Count == 0) break;

            var flippedInBatch = 0;
            foreach (var id in batch)
            {
                if (!await tryFlip(id, nowUtc, ct)) continue; // already flipped or re-opened (AC-028-5)

                flippedInBatch++;
                var envelope = new EventEnvelope
                {
                    EventId = Guid.NewGuid(),
                    Type = EventType.CollectionStatusChanged,
                    Version = 1,
                    OccurredAtUtc = nowUtc,
                    CorrelationId = Guid.NewGuid(), // background job — no W3C trace context
                    PartitionKey = id.ToString("n"),
                    Payload = new
                    {
                        collectionId = id,
                        from = CollectionStatus.WireName(from),
                        to = CollectionStatus.WireName(to),
                        reason
                    }
                };
                await _eventPublisher.PublishAsync(envelope, ct);
                _telemetry.LogEvent(TelemetryEvents.CollectionStatusChanged);
            }

            total += flippedInBatch;

            // Stop on a zero-flip batch or a short batch.
            if (flippedInBatch == 0 || batch.Count < BatchSize) break;
        }

        return total;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire collection due: {PastDue} past due, {Closed} closed")]
    private static partial void LogSwept(ILogger logger, int pastDue, int closed);
}
