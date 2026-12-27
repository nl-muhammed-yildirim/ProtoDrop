using Microsoft.EntityFrameworkCore;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// The owner storage meter query shared by <see cref="TransferStore"/> and <see cref="AlbumContributionStore"/>, so the pre-check, the plan usage and the in-transaction album check read one number.
/// </summary>
internal static class StorageMeter
{
    /// <summary>
    /// T-010-04 (US-010-03 / AC-010-1): count UNIQUE BlobRefs — a re-send adds FileItem rows pointing at the same
    /// BlobRefId(s) without changing the original's Status, so summing Transfer.TotalBytes per row double-counts.
    /// D-37: the owner's referenced collection-entry blobs and (US-036-01) album blobs are added to the same SUM (one meter).
    /// </summary>
    /// <param name="db">Context to run the query on (the caller's transaction connection when one is open).</param>
    /// <param name="ownerId">The owner.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Total live bytes of the owner.</returns>
    internal static async Task<long> ActiveBytesAsync(WaDbContext db, Guid ownerId, CancellationToken ct)
    {
        // (a) active personal transfer ids for this owner (US-040-04: workspace-attributed transfers sit on the workspace meter) — Status IN (1,3,5): a Scheduled transfer is live and holds its blobs (US-022-01, D-5).
        var activeIds = db.Set<Transfer>()
            .Where(t => t.OwnerAppUserId == ownerId && t.WorkspaceId == null && (t.Status == 1 || t.Status == 3 || t.Status == TransferStatus.Scheduled))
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

    /// <summary>US-040-04 (FR-043-4): the workspace meter — unique BlobRefs of the workspace's active transfers (Status IN (1,3,5)); no collection or album sets (those stay personal).</summary>
    /// <param name="db">Context to run the query on.</param>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Total live bytes of the workspace.</returns>
    internal static async Task<long> WorkspaceActiveBytesAsync(WaDbContext db, Guid workspaceId, CancellationToken ct)
    {
        var activeIds = db.Set<Transfer>()
            .Where(t => t.WorkspaceId == workspaceId && (t.Status == 1 || t.Status == 3 || t.Status == TransferStatus.Scheduled))
            .Select(t => t.Id);
        var blobIds = db.Set<FileItem>()
            .Where(f => f.TransferId != null && activeIds.Contains(f.TransferId.Value))
            .Select(f => f.BlobRefId)
            .Distinct();
        return await db.Set<BlobRef>()
            .Where(b => blobIds.Contains(b.Id))
            .SumAsync(b => b.SizeBytes, ct);
    }
}
