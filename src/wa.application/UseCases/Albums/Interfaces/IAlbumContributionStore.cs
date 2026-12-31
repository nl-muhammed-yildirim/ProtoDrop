using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>Persistence port for contributor links and album items (US-036-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface IAlbumContributionStore
{
    /// <summary>Reads an album by its id.</summary>
    /// <param name="albumId">The album.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The album, or null when there is none.</returns>
    Task<Album?> FindAlbumAsync(Guid albumId, CancellationToken ct);

    /// <summary>Reads a contributor link row.</summary>
    /// <param name="tokenId">The id the signed link carries.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The row, or null when there is none.</returns>
    Task<ContributorToken?> FindTokenAsync(Guid tokenId, CancellationToken ct);

    /// <summary>Counts the items and bytes of each album.</summary>
    /// <param name="albumIds">The albums.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Totals per album; an album without items is left out.</returns>
    Task<IReadOnlyDictionary<Guid, AlbumTotals>> GetTotalsAsync(IReadOnlyCollection<Guid> albumIds, CancellationToken ct);

    /// <summary>Turns off every live link of the album and stores the new one, in one transaction under a lock on the album row.</summary>
    /// <param name="token">The new link row.</param>
    /// <param name="nowUtc">UTC instant stored as the revocation time of the earlier links.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see cref="AlbumInviteOutcome.Issued"/> when stored; otherwise nothing was written.</returns>
    Task<AlbumInviteOutcome> IssueTokenAsync(ContributorToken token, DateTime nowUtc, CancellationToken ct);

    /// <summary>
    /// Stores blobs and items in one transaction under a lock on the album row and then on the owner row. The checks run in order: link, album status (contributor only), owner quota, then cap.
    /// Assigns each item its sort order and updates the link's contributor name.
    /// </summary>
    /// <param name="items">What to store.</param>
    /// <param name="nowUtc">UTC instant the link's expiry is checked against.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see cref="AlbumSaveOutcome.Saved"/> when stored; every other outcome has rolled back.</returns>
    Task<AlbumSaveOutcome> SaveItemsAsync(AlbumItemsToSave items, DateTime nowUtc, CancellationToken ct);

    /// <summary>US-036-04: sets the album status in one transaction under a lock on the album row; writes only when it changes.</summary>
    /// <param name="albumId">The album.</param>
    /// <param name="ownerId">The session user; another user's album answers like an unknown one.</param>
    /// <param name="status">The new <see cref="AlbumStatus"/> byte.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The status before the call, or null when the album is unknown or not the user's (nothing written).</returns>
    Task<byte?> SetStatusAsync(Guid albumId, Guid ownerId, byte status, CancellationToken ct);

    /// <summary>T-036-02-02: makes one item of the album its cover, in one transaction under a lock on the album row; writes <c>CoverBlobRefId</c> = the item's blob reference only when it changes.</summary>
    /// <param name="albumId">The album.</param>
    /// <param name="ownerId">The session user; another user's album answers like an unknown one.</param>
    /// <param name="itemId">The item to show first.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see cref="AlbumCoverOutcome.Set"/> when stored; every other outcome has written nothing.</returns>
    Task<AlbumCoverOutcome> SetCoverAsync(Guid albumId, Guid ownerId, Guid itemId, CancellationToken ct);
}

/// <summary>Number and size of the items of one album.</summary>
/// <param name="ItemCount">Number of items.</param>
/// <param name="SizeBytes">Total bytes of the items.</param>
public readonly record struct AlbumTotals(int ItemCount, long SizeBytes);

/// <summary>Result of issuing a contributor link.</summary>
public enum AlbumInviteOutcome
{
    /// <summary>The link is stored.</summary>
    Issued,

    /// <summary>The album does not exist.</summary>
    NotFound,

    /// <summary>The album is closed.</summary>
    Closed
}

/// <summary>Result of saving contributed items.</summary>
public enum AlbumSaveOutcome
{
    /// <summary>The items are stored.</summary>
    Saved,

    /// <summary>The album does not exist.</summary>
    NotFound,

    /// <summary>The link was revoked or has expired.</summary>
    LinkUpdated,

    /// <summary>The album is closed to contributors.</summary>
    Closed,

    /// <summary>The items would take the owner's storage past STORAGE_QUOTA; checked before the cap (the plan error wins, US-034-03).</summary>
    StorageFull,

    /// <summary>The items would take the album past its size cap.</summary>
    Full
}

/// <summary>The rows one finalize stores.</summary>
/// <param name="AlbumId">The album.</param>
/// <param name="ContributorTokenId">The contributor link used; null for the owner.</param>
/// <param name="ContributorName">Name to keep on the link; null clears it.</param>
/// <param name="Blobs">One ref-counted blob per item.</param>
/// <param name="Items">The items, each pointing at one of <paramref name="Blobs"/>.</param>
/// <param name="StorageQuota">The owner's plan STORAGE_QUOTA in bytes (TA-3.4), re-checked in the transaction.</param>
public sealed record AlbumItemsToSave(Guid AlbumId, Guid? ContributorTokenId, string? ContributorName, IReadOnlyList<BlobRef> Blobs, IReadOnlyList<AlbumItem> Items, long StorageQuota);
