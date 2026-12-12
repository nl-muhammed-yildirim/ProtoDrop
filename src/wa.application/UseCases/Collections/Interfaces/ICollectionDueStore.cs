namespace wa.application.UseCases.Collections;

/// <summary>
/// US-028-01 (FR-028-1/6, TA-6.1): DB surface of the f-expire collection-due sub-step — flips due Open collections to PastDue.
/// US-028-03 (FR-028-3): also closes PastDue collections whose grace has ended.
/// Implemented by CollectionDueStore in wa.infrastructure.Persistence (fresh DbContext per call). The predicates mirror
/// <c>CollectionLifecycle.IsPastDue</c> and <c>CollectionLifecycle.IsGraceOver</c>.
/// </summary>
public interface ICollectionDueStore
{
    /// <summary>Claim the 15-min window via JobRun (JobKey='collection-due', RunAtUtc=trunc(now,15m)). Returns false if already claimed.</summary>
    /// <param name="runWindowStartUtc">Start of the 15-minute window being claimed.</param>
    /// <param name="lockUntilUtc">UTC instant until which other instances must not run the job.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when this instance claimed the window; <see langword="false"/> when another already did.</returns>
    Task<bool> TryClaimAsync(DateTime runWindowStartUtc, DateTime lockUntilUtc, CancellationToken ct);

    /// <summary>Scan IX_Collection_Due for Status=Open AND DueAtUtc &lt;= now, oldest due first, up to batchSize ids.</summary>
    /// <param name="nowUtc">Current UTC time; Open collections due at or before it are returned.</param>
    /// <param name="batchSize">Maximum number of ids to return.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The ids of the due Open collections, oldest due first.</returns>
    Task<IReadOnlyList<Guid>> GetPastDueBatchAsync(DateTime nowUtc, int batchSize, CancellationToken ct);

    /// <summary>Conditional flip Open → PastDue (only if still Open and due). Returns true only when this call flipped the row.</summary>
    /// <param name="collectionId">Id of the due collection.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when this call flipped the row; <see langword="false"/> when it was already flipped, re-opened or deleted.</returns>
    Task<bool> TryMarkPastDueAsync(Guid collectionId, DateTime nowUtc, CancellationToken ct);

    /// <summary>Scan IX_Collection_Due for Status=PastDue AND DueAtUtc + grace &lt;= now (US-028-03), oldest due first, up to batchSize ids.</summary>
    /// <param name="nowUtc">Current UTC time; PastDue collections whose grace ended at or before it are returned.</param>
    /// <param name="batchSize">Maximum number of ids to return.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The ids of the PastDue collections whose grace is over, oldest due first.</returns>
    Task<IReadOnlyList<Guid>> GetGraceOverBatchAsync(DateTime nowUtc, int batchSize, CancellationToken ct);

    /// <summary>Conditional flip PastDue → Closed with ClosedAtUtc = now (only if still PastDue and the grace is over). Returns true only when this call flipped the row.</summary>
    /// <param name="collectionId">Id of the collection whose grace ended.</param>
    /// <param name="nowUtc">Current UTC time; stored as ClosedAtUtc.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when this call closed the row; <see langword="false"/> when it was already closed, re-opened or deleted.</returns>
    Task<bool> TryCloseAsync(Guid collectionId, DateTime nowUtc, CancellationToken ct);

    /// <summary>Mark the JobRun as finished.</summary>
    /// <param name="runWindowStartUtc">Start of the claimed window.</param>
    /// <param name="finishedAtUtc">UTC instant stored as the finish time.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    Task CompleteClaimAsync(DateTime runWindowStartUtc, DateTime finishedAtUtc, CancellationToken ct);
}
