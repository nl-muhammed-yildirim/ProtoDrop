using wa.domain;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// T-001-10: minimal DB surface the finalize handler needs (avoids a circular project reference to wa.infrastructure).
/// Implemented by <c>wa.infrastructure.Persistence.WaDbContext</c> via a thin singleton adapter that opens a fresh WaDbContext per call.
/// </summary>
public interface ITransferStore
{
    /// <summary>Tells whether a transfer already uses a link id; used to detect a collision of a freshly minted id.</summary>
    /// <param name="linkId">Candidate 8-character link id.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when a transfer has that link id; otherwise <see langword="false"/>.</returns>
    Task<bool> TransferExistsByLinkIdAsync(string linkId, CancellationToken ct);
    /// <summary>Persists a finalized draft in one transaction: the transfer, its blob references, its file rows and the idempotency record.</summary>
    /// <param name="transfer">The new draft transfer.</param>
    /// <param name="blobRefs">New blob references, one per copied file.</param>
    /// <param name="fileItems">New file rows.</param>
    /// <param name="idempotencyKey">Record that lets a repeated request return the same result.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    Task SaveFinalizeAsync(Transfer transfer, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, IdempotencyKey idempotencyKey, CancellationToken ct);

    /// <summary>Bytes held by the user: unique BlobRefs of active transfers (Status IN (1,3,5)) plus BlobRefs of the user's collection entries that are still referenced (RefCount > 0) (D-37). Returns 0 when none. Personal meter: workspace-attributed transfers (US-040-04) are excluded.</summary>
    /// <param name="ownerId">The user whose storage is summed.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The total bytes held by the user's active transfers and collection entries; zero when there are none.</returns>
    Task<long> GetActiveStorageBytesAsync(Guid ownerId, CancellationToken ct);

    /// <summary>COUNT(*) WHERE OwnerAppUserId=@ownerId AND Status IN (1,3,5) AND WorkspaceId IS NULL (personal meter: workspace-attributed transfers excluded, US-040-04).</summary>
    /// <param name="ownerId">The user whose transfers are counted.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of the user's active transfers.</returns>
    Task<int> GetActiveTransferCountAsync(Guid ownerId, CancellationToken ct);

    /// <summary>US-040-04 (FR-043-4): workspace meter — bytes of the unique BlobRefs of active transfers (Status IN (1,3,5)) attributed to the workspace. Returns 0 when none.</summary>
    /// <param name="workspaceId">The workspace whose storage is summed.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The total bytes held by the workspace's active transfers.</returns>
    Task<long> GetWorkspaceActiveStorageBytesAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>US-040-04: COUNT(*) of active transfers (Status IN (1,3,5)) attributed to the workspace.</summary>
    /// <param name="workspaceId">The workspace whose transfers are counted.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of the workspace's active transfers.</returns>
    Task<int> GetWorkspaceActiveTransferCountAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>
    /// T-009-01 (TA-4.1.4): owner-scoped My Files page — non-deleted transfers where OwnerAppUserId=@ownerId, ordered by
    /// CreatedAtUtc DESC, resumed after the given cursor row ((CreatedAtUtc &lt; @afterUtc) OR (= and Id &lt; @afterIdExcluded)),
    /// taking @limit+1 to detect a further page; NextCursor is encoded from the last returned row (null when no next page).
    /// T-009-02 (US-009-02): optional statuses byte set — rows where Status IN the set (null = no status predicate / all).
    /// </summary>
    /// <param name="ownerId">The signed-in user.</param>
    /// <param name="afterUtc">Cursor: CreatedAtUtc of the last row of the previous page; null for the first page.</param>
    /// <param name="afterIdExcluded">Cursor: Id of the last row of the previous page, to break ties.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="statuses">Status bytes to include; null for all statuses.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>One page of rows and the cursor of the next page (null when there is none).</returns>
    Task<(List<MyTransferRow> Items, string? NextCursor)> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, IReadOnlyCollection<byte>? statuses, CancellationToken ct);

    /// <summary>US-043-04 (FR-043-6): <see cref="ListByOwnerAsync"/> narrowed to one workspace; null = no workspace predicate. Default delegates when null and refuses otherwise.</summary>
    /// <param name="ownerId">The signed-in user.</param>
    /// <param name="afterUtc">Cursor: CreatedAtUtc of the last row of the previous page; null for the first page.</param>
    /// <param name="afterIdExcluded">Cursor: Id of the last row of the previous page, to break ties.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="statuses">Status bytes to include; null for all statuses.</param>
    /// <param name="workspaceId">Workspace to keep; null for every row.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>One page of rows and the cursor of the next page (null when there is none).</returns>
    Task<(List<MyTransferRow> Items, string? NextCursor)> ListByOwnerScopedAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, IReadOnlyCollection<byte>? statuses, Guid? workspaceId, CancellationToken ct) =>
        workspaceId is null
            ? ListByOwnerAsync(ownerId, afterUtc, afterIdExcluded, limit, statuses, ct)
            : throw new NotSupportedException("This store does not filter by workspace.");

    /// <summary>
    /// T-009-03 (TA-4.2#15): owner-scoped My Files detail — non-deleted row where Id=@id AND OwnerAppUserId=@ownerId
    /// (both predicates in ONE query → foreign owner / guest / deleted are indistinguishable nulls), plus the files +
    /// recipients projections; null when no match. Three bounded queries total (AC-009-1: no extra round-trips per row).
    /// </summary>
    /// <param name="ownerId">The signed-in user.</param>
    /// <param name="id">Transfer id.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The transfer with files and recipients, or <see langword="null"/> when it is missing, foreign or deleted.</returns>
    Task<GetMyTransferResult?> GetByOwnerAsync(Guid ownerId, Guid id, CancellationToken ct);

    /// <summary>
    /// T-009-04 (TA-4.2#17 / FR-009-3): owner delete — the only DB surface behind DELETE /api/v1/transfers/{id}.
    /// Owner-scoped single-row predicate: Id=@id AND OwnerAppUserId=@ownerId AND Status != 4 in ONE query →
    /// foreign-owner / guest (NULL) / already-deleted rows are all indistinguishable nulls (no FORBIDDEN; EC-009-2).
    /// Soft-delete only (TA-3.1: Status=4 + DeletedAtUtc=@deletedAtUtc — NO hard delete), then decrement each distinct
    /// FileItem's BlobRef.RefCount by how many rows reference it in this transfer, clamping to zero and setting
    /// PhysicallyDeletedAtUtc = deletedAtUtc.AddHours(24) (the F-TRF-005 expiry idiom — same 24 h buffer). Reason is
    /// NOT a parameter (event-payload-only — US-011-02 admin reuse keeps this signature stable).
    /// Three bounded queries total per request (AC-009-1). Returns the non-null MarkDeleteResult when a row matched.
    /// </summary>
    /// <param name="id">Transfer id.</param>
    /// <param name="ownerId">The signed-in user; only this owner's transfer is deleted.</param>
    /// <param name="deletedAtUtc">UTC instant stored as the deletion time.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The link id and deletion time of the deleted transfer, or <see langword="null"/> when no matching live transfer exists.</returns>
    Task<MarkDeleteResult?> MarkDeletedAsync(Guid id, Guid ownerId, DateTime deletedAtUtc, CancellationToken ct);
}
