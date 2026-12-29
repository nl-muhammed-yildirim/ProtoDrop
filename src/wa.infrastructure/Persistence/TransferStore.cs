using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Transfers; // T-009-01: CursorCodec (TA-4.1.4 pin) for ListByOwnerAsync's nextCursor

namespace wa.infrastructure.Persistence;

/// <summary>
/// T-001-10: thin adapter over WaDbContext implementing ITransferStore — the only DB surface the finalize handler needs.
/// Registered as a singleton; opens a fresh WaDbContext per call (CHORE-dbcontext-lifetime).
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class TransferStore(IDbContextFactory<WaDbContext> factory) : ITransferStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<bool> TransferExistsByLinkIdAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Transfer>().AnyAsync(t => t.LinkId == linkId, ct);
    }

    /// <inheritdoc />
    /// <remarks>
    /// T-010-04 (US-010-03 / AC-010-1): count UNIQUE BlobRefs — a re-send adds FileItem rows pointing at the same
    /// BlobRefId(s) without changing the original's Status, so summing Transfer.TotalBytes per row double-counts.
    /// Sum BlobRef.SizeBytes over distinct blob ids instead (three bounded queries; EF folds them to one subquery).
    /// D-37: the owner's referenced collection-entry blobs are added to the same SUM (one meter).
    /// Query body: StorageMeter.ActiveBytesAsync.
    /// </remarks>
    public async Task<long> GetActiveStorageBytesAsync(Guid ownerId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await StorageMeter.ActiveBytesAsync(db, ownerId, ct);
    }

    /// <inheritdoc />
    public async Task<int> GetActiveTransferCountAsync(Guid ownerId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Transfer>()
            .Where(t => t.OwnerAppUserId == ownerId && t.WorkspaceId == null && (t.Status == 1 || t.Status == 3 || t.Status == TransferStatus.Scheduled))
            .CountAsync(ct);
    }

    /// <inheritdoc />
    public async Task<long> GetWorkspaceActiveStorageBytesAsync(Guid workspaceId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await StorageMeter.WorkspaceActiveBytesAsync(db, workspaceId, ct);
    }

    /// <inheritdoc />
    public async Task<int> GetWorkspaceActiveTransferCountAsync(Guid workspaceId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Transfer>()
            .Where(t => t.WorkspaceId == workspaceId && (t.Status == 1 || t.Status == 3 || t.Status == TransferStatus.Scheduled))
            .CountAsync(ct);
    }

    /// <inheritdoc />
    /// <remarks>
    /// T-009-01 (TA-4.1.4): owner-scoped My Files page. Single query — OrderByDescending(CreatedAtUtc) + cursor predicate
    /// (CreatedAtUtc &lt; @afterUtc OR (= AND Id &lt; @afterIdExcluded)) + Take(limit+1) for next-page detection; RecipientCount
    /// via scalar subquery over EmailRecipient (EF translates to a scalar subselect — no N+1); Name = first FileItem.OriginalName
    /// ordered by SortOrder then Id, or literal "Transfer" when the transfer has no files (no SelectMany per row).
    /// </remarks>
    public Task<(List<MyTransferRow> Items, string? NextCursor)> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, IReadOnlyCollection<byte>? statuses, CancellationToken ct)
        => ListByOwnerScopedAsync(ownerId, afterUtc, afterIdExcluded, limit, statuses, null, ct);

    /// <inheritdoc />
    /// <remarks>US-043-04 (FR-043-6): the owner-scoped page narrowed to one workspace (IX_Transfer_WS); each row carries its workspace through scalar subqueries (no N+1).</remarks>
    public async Task<(List<MyTransferRow> Items, string? NextCursor)> ListByOwnerScopedAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, IReadOnlyCollection<byte>? statuses, Guid? workspaceId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var rows = await db.Set<Transfer>()
            .Where(t => t.OwnerAppUserId == ownerId && t.DeletedAtUtc == null)
            // T-009-02 (US-009-02): status predicate only when a byte set is given — null = all.
            .Where(t => statuses == null || statuses.Contains(t.Status))
            .Where(t => workspaceId == null || t.WorkspaceId == workspaceId)
            .Where(t => afterUtc == null || t.CreatedAtUtc < afterUtc.Value || (t.CreatedAtUtc == afterUtc.Value && t.Id < afterIdExcluded!.Value))
            .OrderByDescending(t => t.CreatedAtUtc)
            .ThenByDescending(t => t.Id)
            .Take(limit + 1)
            .Select(t => new
            {
                Id = t.Id,
                CreatedAtUtc = t.CreatedAtUtc,
                Name = db.Set<FileItem>()
                    .Where(f => f.TransferId == t.Id)
                    .OrderBy(f => f.SortOrder)
                    .ThenBy(f => f.Id)
                    .Select(f => f.OriginalName)
                    .FirstOrDefault() ?? "Transfer",
                FileCount = t.FileCount,
                TotalBytes = t.TotalBytes,
                Status = t.Status,
                ExpiresAtUtc = t.ExpiresAtUtc,
                DownloadsCount = t.DownloadsCount,
                MaxDownloads = t.MaxDownloads,
                RecipientCount = db.Set<EmailRecipient>().Count(r => r.TransferId == t.Id),
                // T-009-06: linkId — Copy/View build {origin}/t/{linkId} client-side (no per-row round-trip).
                LinkId = t.LinkId,
                // US-043-04: the transfer's workspace for the row's meta line.
                WorkspaceId = t.WorkspaceId,
                WorkspaceName = db.Set<Workspace>().Where(w => w.Id == t.WorkspaceId).Select(w => w.Name).FirstOrDefault(),
                WorkspaceArchived = db.Set<Workspace>().Any(w => w.Id == t.WorkspaceId && w.Status != Workspace.ActiveStatus)
            })
            .ToListAsync(ct);

        var items = rows.Take(limit)
            .Select(r => new MyTransferRow(r.Id, r.Name, r.FileCount, r.TotalBytes, r.Status, r.ExpiresAtUtc, r.DownloadsCount, r.MaxDownloads, r.RecipientCount, r.LinkId, r.WorkspaceId, r.WorkspaceName, r.WorkspaceArchived))
            .ToList();
        // TA-4.1.4: cursor = base64("{createdAtUtc:O}:{id:N}") of the last returned row — null when no next page.
        var nextCursor = rows.Count > limit
            ? CursorCodec.Encode(rows[limit - 1].CreatedAtUtc, rows[limit - 1].Id)
            : null;

        return (items, nextCursor);
    }

    /// <inheritdoc />
    /// <remarks>
    /// T-009-03 (TA-4.2#15): owner-scoped My Files detail — three bounded queries total (AC-009-1: no per-row round-trips).
    /// Row predicate Id=@id AND OwnerAppUserId=@ownerId AND DeletedAtUtc==null in ONE query → foreign owner / guest-created
    /// / deleted / unknown id are all indistinguishable nulls (no FORBIDDEN path; enumeration-safe). Separate projections for
    /// files + recipients (PublicTransferStore.GetByLinkIdAsync idiom — no navigation from Transfer; golden rule 8: no EF
    /// entities in use cases), AsNoTracking throughout.
    /// </remarks>
    public async Task<GetMyTransferResult?> GetByOwnerAsync(Guid ownerId, Guid id, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var t = await db.Set<Transfer>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id && t.OwnerAppUserId == ownerId && t.DeletedAtUtc == null, ct);
        if (t is null) return null;

        var files = await db.Set<FileItem>()
            .AsNoTracking()
            .Where(f => f.TransferId == id)
            .OrderBy(f => f.SortOrder)
            .ThenBy(f => f.Id)
            .Select(f => new GetMyTransferFile(f.OriginalName, f.SizeBytes))
            .ToListAsync(ct);

        // Row Name = first file's OriginalName by SortOrder/Id or "Transfer" — mirrors ListByOwnerAsync's row shape (FR-009-1).
        var name = files.FirstOrDefault()?.Name ?? "Transfer";

        var recipients = await db.Set<EmailRecipient>()
            .AsNoTracking()
            .Where(r => r.TransferId == id)
            .OrderBy(r => r.Id)
            .Select(r => r.Address)
            .ToListAsync(ct);

        return new GetMyTransferResult(
            new MyTransferRow(t.Id, name, t.FileCount, t.TotalBytes, t.Status, t.ExpiresAtUtc, t.DownloadsCount, t.MaxDownloads, recipients.Count, t.LinkId),
            files, recipients);
    }

    /// <inheritdoc />
    /// <remarks>
    /// T-009-04 (TA-4.2#17 / FR-009-3): owner delete — soft-delete only + RefCount decrement (mirrors
    /// ExpiryDeletionStore.DeleteTransfersAsync's idiom for a SINGLE transfer, three bounded queries total).
    /// </remarks>
    public async Task<MarkDeleteResult?> MarkDeletedAsync(Guid id, Guid ownerId, DateTime deletedAtUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // 1. Load the row with owner-scoped predicate (Id=@id AND OwnerAppUserId=@ownerId AND Status != 4).
        var t = await db.Set<Transfer>()
            .FirstOrDefaultAsync(t => t.Id == id && t.OwnerAppUserId == ownerId && t.Status != 4, ct);
        if (t is null) return null; // foreign owner / guest / already-deleted / unknown → handler returns null → NOT_FOUND (tx disposed → rolled back)

        // 2. Soft-delete the row (TA-3.1: NO hard delete).
        t.Status = 4;
        t.DeletedAtUtc = deletedAtUtc;

        // 3. Decrement RefCount for each distinct BlobRefId referenced by this transfer's FileItems.
        var blobIds = await db.Set<FileItem>()
            .AsNoTracking()
            .Where(f => f.TransferId == id)
            .Select(f => f.BlobRefId)
            .Distinct()
            .ToListAsync(ct);

        if (blobIds.Count > 0)
        {
            var blobRefs = await db.Set<BlobRef>()
                .Where(b => blobIds.Contains(b.Id))
                .ToListAsync(ct);

            var nowPlusBuffer = deletedAtUtc.AddHours(24); // FR-009-3: same 24h buffer as expiry idiom (TA-3.1)

            foreach (var blob in blobRefs)
            {
                blob.RefCount -= 1;
                if (blob.RefCount <= 0)
                {
                    blob.RefCount = 0; // clamp to zero
                    blob.PhysicallyDeletedAtUtc = nowPlusBuffer;
                }
            }

        }

        await db.SaveChangesAsync(ct);

        // 4. US-023-04 (FR-023-6): analytics live exactly as long as the transfer — hard-delete its DownloadEvent rows in the same transaction.
        await db.Set<DownloadEvent>()
            .Where(e => e.TransferId == id)
            .ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);

        return new MarkDeleteResult(deletedAtUtc, t.LinkId);
    }

    /// <inheritdoc />
    public async Task SaveFinalizeAsync(Transfer transfer, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, IdempotencyKey idempotencyKey, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Set<Transfer>().Add(transfer);
        foreach (var br in blobRefs)
            db.Set<BlobRef>().Add(br);
        foreach (var fi in fileItems)
            db.Set<FileItem>().Add(fi);

        // The middleware's pending row (or an expired one) may already exist: update it instead of a blind INSERT (PK_Idem).
        var existing = await db.Set<IdempotencyKey>().FirstOrDefaultAsync(k => k.Key == idempotencyKey.Key, ct);
        if (existing is not null)
        {
            existing.ResultJson = idempotencyKey.ResultJson;
            existing.TransferId = idempotencyKey.TransferId;
            existing.StatusCode = idempotencyKey.StatusCode;
            existing.ExpiresAtUtc = idempotencyKey.ExpiresAtUtc;
        }
        else
        {
            db.Set<IdempotencyKey>().Add(idempotencyKey);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
