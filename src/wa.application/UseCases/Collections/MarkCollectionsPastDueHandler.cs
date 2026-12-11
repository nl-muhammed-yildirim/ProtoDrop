using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-028-01 (FR-028-1/5/6, AC-028-1/5, EC-028-2): f-expire collection-due sub-step. Flips due Open collections to PastDue and
/// emits collection.status_changed. Claimed per 15-min window via JobRun (JobKey "collection-due", TA-6.1/6.3); the per-row
/// conditional UPDATE is the second guard. The scan is stateless, so a missed run is caught by the next.
/// </summary>
/// <param name="store">Store that claims the window and flips due collections to PastDue.</param>
/// <param name="eventPublisher">Publishes the <c>collection.status_changed</c> event for each flipped collection.</param>
/// <param name="logger">Logger for diagnostics (never logs addresses).</param>
/// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
public sealed partial class MarkCollectionsPastDueHandler(
    ICollectionDueStore store,
    IEventPublisher eventPublisher,
    ILogger<MarkCollectionsPastDueHandler> logger,
    TimeProvider timeProvider)
{
    /// <summary>The <c>reason</c> carried by the status-changed event when the timer flips a collection.</summary>
    public const string DueReachedReason = "due_reached";

    private const int BatchSize = 500; // TA-6.3 architecture constant, not a plan limit

    private readonly ICollectionDueStore _store = store;
    private readonly IEventPublisher _eventPublisher = eventPublisher;
    private readonly ILogger<MarkCollectionsPastDueHandler> _logger = logger;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <summary>Run the sub-step. Returns the number of collections flipped (0 if the claim was lost or nothing was due).</summary>
    /// <param name="nowUtc">Current UTC time; defines the 15-minute claim window and which collections are due.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of collections flipped to PastDue; zero when the claim was lost or nothing was due.</returns>
    public async Task<int> RunAsync(DateTime nowUtc, CancellationToken ct)
    {
        var runWindowStart = ExpireTransfersHandler.TruncateTo15Min(nowUtc);
        if (!await _store.TryClaimAsync(runWindowStart, nowUtc.AddMinutes(10), ct))
            return 0;

        try
        {
            var total = 0;
            while (true)
            {
                var batch = await _store.GetPastDueBatchAsync(nowUtc, BatchSize, ct);
                if (batch.Count == 0) break;

                var flippedInBatch = 0;
                foreach (var id in batch)
                {
                    if (!await _store.TryMarkPastDueAsync(id, nowUtc, ct)) continue; // already flipped or re-opened (AC-028-5)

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
                            from = CollectionStatus.WireName(CollectionStatus.Open),
                            to = CollectionStatus.WireName(CollectionStatus.PastDue),
                            reason = DueReachedReason
                        }
                    };
                    await _eventPublisher.PublishAsync(envelope, ct);
                }

                total += flippedInBatch;

                // Stop on a zero-flip batch or a short batch.
                if (flippedInBatch == 0 || batch.Count < BatchSize) break;
            }

            LogMarkedPastDue(_logger, total);
            return total;
        }
        finally
        {
            await _store.CompleteClaimAsync(runWindowStart, _timeProvider.GetUtcNow().UtcDateTime, ct);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire collection due: {Count} collections past due")]
    private static partial void LogMarkedPastDue(ILogger logger, int count);
}
