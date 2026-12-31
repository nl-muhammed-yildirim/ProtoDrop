using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>
/// Shared reader of one page of an album's items (US-036-02, T-036-02-02): used by the public handler after its link and token checks and by the owner handler after its owner check.
/// The first page starts with the cover, followed by the other items in upload order; the cover is left out of later pages.
/// </summary>
internal static class AlbumItemPage
{
    /// <summary>Reads one page of items of an album the caller may already see.</summary>
    /// <param name="items">Read port for album items.</param>
    /// <param name="minter">Mints the thumbnail read URLs.</param>
    /// <param name="album">The album.</param>
    /// <param name="cursor">Opaque cursor of the previous page; null or empty for the first page.</param>
    /// <param name="limit">Page size, 1 to 25.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The page, never gated.</returns>
    /// <exception cref="wa.domain.Transfers.CursorFormatException">The cursor is not valid.</exception>
    internal static async Task<ListAlbumItemsResult> ReadAsync(
        IAlbumItemStore items, IAlbumSasMinter minter, Album album, string? cursor, int limit, CancellationToken ct)
    {
        int? after = string.IsNullOrEmpty(cursor) ? null : AlbumItemCursor.Decode(cursor);
        var cover = await items.FindCoverAsync(album.Id, album.CoverBlobRefId, ct);
        var page = new List<AlbumItem>(limit);
        if (after is null && cover is not null) page.Add(cover);

        var room = limit - page.Count;
        var rows = await items.ListAsync(album.Id, cover?.Id, after, room + 1, ct);
        var hasMore = rows.Count > room;
        var taken = rows.Take(room).ToList();
        page.AddRange(taken);

        // The cursor tracks the last NON-cover item (-1 when none yet), so a cover that sits later in upload order skips no item.
        var next = hasMore ? AlbumItemCursor.Encode(taken.Count > 0 ? taken[^1].SortOrder : -1) : null;
        var views = page.Select(i => View(minter, album.Id, i, cover is not null && i.Id == cover.Id)).ToList();
        return new ListAlbumItemsResult(false, views, next);
    }

    private static AlbumItemView View(IAlbumSasMinter minter, Guid albumId, AlbumItem item, bool isCover)
    {
        var type = item.ContentType ?? string.Empty;
        return new AlbumItemView(item.Id, item.OriginalName, type, item.SizeBytes, isCover, AlbumItemThumb.UrlOrNull(minter, albumId, item));
    }
}
