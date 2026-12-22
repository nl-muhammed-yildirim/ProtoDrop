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
    /// </remarks>
    public async Task<long> GetActiveStorageBytesAsync(Guid ownerId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // (a) active transfer ids for this owner — Status IN (1,3,5): a Scheduled transfer is live and holds its blobs (US-022-01, D-5).
        var activeIds = db.Set<Transfer>()
            .Where(t => t.OwnerAppUserId == ownerId && (t.Status == 1 || t.Status == 3 || t.Status == TransferStatus.Scheduled))
            .Select(t => t.Id);

        // (b) distinct blob ids those transfers' FileItems reference.
        var blobIds = db.Set<FileItem>()
            .Where(f => f.TransferId != null && activeIds.Contains(f.TransferId.Value))
            .Select(f => f.BlobRefId)
            .Distinct();

        // (d) D-37: blobs of the owner's collection entries — every entry status; a blob counts while its BlobRef is referenced
        // (RefCount > 0) and its FileItem row exists, so a delete frees it the same way as a transfer blob.
        var ownerCollectionIds = db.Set<Collection>()
            .Where(c => c.OwnerAppUserId == ownerId)
            .Select(c => c.Id);
        var ownerEntryIds = db.Set<CollectionEntry>()
            .Where(e => ownerCollectionIds.Contains(e.CollectionId))
            .Select(e => e.Id);
        var collectionBlobIds = db.Set<FileItem>()
            .Where(f => f.CollectionEntryId != null && ownerEntryIds.Contains(f.CollectionEntryId.Value))
            .Select(f => f.BlobRefId);

        // (e) US-036-01: blobs of the items in the owner's albums, counted like collection blobs.
        var ownerAlbumIds = db.Set<Album>()
            .Where(a => a.OwnerAppUserId == ownerId)
            .Select(a => a.Id);
        var albumBlobIds = db.Set<AlbumItem>()
            .Where(i => ownerAlbumIds.Contains(i.AlbumId))
            .Select(i => i.BlobRefId);

        // (c) sum each physical blob once — transfer, collection and album blobs never share a BlobRef, so OR-ing the sets cannot double-count.
        return await db.Set<BlobRef>()
            .Where(b => blobIds.Contains(b.Id) || (b.RefCount > 0 && (collectionBlobIds.Contains(b.Id) || albumBlobIds.Contains(b.Id))))
            .SumAsync(b => b.SizeBytes, ct);
    }

    /// <inheritdoc />
    public async Task<int> GetActiveTransferCountAsync(Guid ownerId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Transfer>()
            .Where(t => t.OwnerAppUserId == ownerId && (t.Status == 1 || t.Status == 3 || t.Status == TransferStatus.Scheduled))
            .CountAsync(ct);
    }

    /// <inheritdoc />
    /// <remarks>
    /// T-009-01 (TA-4.1.4): owner-scoped My Files page. Single query — OrderByDescending(CreatedAtUtc) + cursor predicate
    /// (CreatedAtUtc &lt; @afterUtc OR (= AND Id &lt; @afterIdExcluded)) + Take(limit+1) for next-page detection; RecipientCount
    /// via scalar subquery over EmailRecipient (EF translates to a scalar subselect — no N+1); Name = first FileItem.OriginalName
    /// ordered by SortOrder then Id, or literal "Transfer" when the transfer has no files (no SelectMany per row).
    /// </remarks>
    public async Task<(List<MyTransferRow> Items, string? NextCursor)> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, IReadOnlyCollection<byte>? statuses, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var rows = await db.Set<Transfer>()
            .Where(t => t.OwnerAppUserId == ownerId && t.DeletedAtUtc == null)
            // T-009-02 (US-009-02): status predicate only when a byte set is given — null = all.
            .Where(t => statuses == null || statuses.Contains(t.Status))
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
                LinkId = t.LinkId
            })
            .ToListAsync(ct);

        var items = rows.Take(limit)
            .Select(r => new MyTransferRow(r.Id, r.Name, r.FileCount, r.TotalBytes, r.Status, r.ExpiresAtUtc, r.DownloadsCount, r.MaxDownloads, r.RecipientCount, r.LinkId))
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
