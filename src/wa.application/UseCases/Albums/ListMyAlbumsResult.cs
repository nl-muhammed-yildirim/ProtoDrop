namespace wa.application.UseCases.Albums;

/// <summary>One My Albums row. ItemCount and SizeBytes are computed from the album items (F-ALB-003).</summary>
/// <param name="Id">Album id.</param>
/// <param name="LinkId">The public link ID.</param>
/// <param name="Title">Album title.</param>
/// <param name="ItemCount">Number of items in the album.</param>
/// <param name="SizeBytes">Total bytes of the album's items.</param>
/// <param name="MaxSizeBytes">The album's cap in bytes; null = the owner's plan quota (FR-034-1).</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.AlbumStatus"/>.</param>
/// <param name="CreatedAtUtc">UTC creation instant.</param>
/// <param name="CoverThumbUrl">Thumbnail read URL of the cover (the chosen cover, else the first item, EC-034-3); null for an empty album or an item type without a thumbnail.</param>
public sealed record MyAlbumRow(Guid Id, string LinkId, string Title, int ItemCount, long SizeBytes, long? MaxSizeBytes, byte Status, DateTime CreatedAtUtc, Uri? CoverThumbUrl);

/// <summary>A page of My Albums rows.</summary>
/// <param name="Items">The rows, newest first.</param>
/// <param name="NextCursor">Opaque cursor for the next page; null on the last page.</param>
public sealed record ListMyAlbumsResult(IReadOnlyList<MyAlbumRow> Items, string? NextCursor);
