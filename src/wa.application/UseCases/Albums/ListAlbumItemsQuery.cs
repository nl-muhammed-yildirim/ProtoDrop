using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>Anonymous read of one page of an album's items (US-036-02, AC-036-2).</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
/// <param name="UnlockToken">The album unlock token (US-034-02), if the caller holds one.</param>
/// <param name="Cursor">Opaque cursor of the previous page; null for the first page.</param>
/// <param name="Limit">Page size, 1 to 25.</param>
public sealed record ListAlbumItemsQuery(string LinkId, string? UnlockToken, string? Cursor, int Limit) : IRequest<ListAlbumItemsResult?>;

/// <summary>One page of album items.</summary>
/// <param name="Gated">True when the album has a password and the token is missing or invalid; the items are withheld.</param>
/// <param name="Items">The items of the page: the cover first on the first page, then upload order.</param>
/// <param name="NextCursor">Cursor of the next page; null on the last page.</param>
public sealed record ListAlbumItemsResult(bool Gated, IReadOnlyList<AlbumItemView> Items, string? NextCursor);

/// <summary>One tile of the grid.</summary>
/// <param name="Id">Item id.</param>
/// <param name="Name">Original file name, shown only when the tile has no thumbnail.</param>
/// <param name="ContentType">Content type the uploader declared; empty when none.</param>
/// <param name="SizeBytes">Size of the original in bytes.</param>
/// <param name="IsCover">True for the cover item.</param>
/// <param name="ThumbUrl">Read URL of the thumbnail; null for types that have none.</param>
public sealed record AlbumItemView(Guid Id, string Name, string ContentType, long SizeBytes, bool IsCover, Uri? ThumbUrl);
