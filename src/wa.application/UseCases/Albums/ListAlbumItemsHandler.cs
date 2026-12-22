using MediatR;
using wa.application.Ports;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-02 (AC-036-1/2, EC-034-3): anonymous page of an album's items. Access is the same as <see cref="GetPublicAlbumHandler"/>: a malformed or unknown
/// link answers null; a password album without a valid album-bound token answers gated and reads no item. The first page starts with the cover
/// (the item of <c>CoverBlobRefId</c>, else the first item), followed by the other items in upload order; the cover is left out of later pages.
/// Image and video items get a thumbnail read URL; every other type shows its name.
/// </summary>
/// <param name="albums">Persistence port for albums.</param>
/// <param name="items">Read port for album items.</param>
/// <param name="tokens">Verifies album unlock tokens.</param>
/// <param name="minter">Mints the thumbnail read URLs.</param>
public sealed class ListAlbumItemsHandler(IAlbumStore albums, IAlbumItemStore items, IUnlockTokenMinter tokens, IAlbumSasMinter minter)
    : IRequestHandler<ListAlbumItemsQuery, ListAlbumItemsResult?>
{
    private readonly IAlbumStore _albums = albums;
    private readonly IAlbumItemStore _items = items;
    private readonly IUnlockTokenMinter _tokens = tokens;
    private readonly IAlbumSasMinter _minter = minter;

    /// <inheritdoc />
    /// <exception cref="wa.domain.Transfers.CursorFormatException">The cursor is not valid.</exception>
    public async Task<ListAlbumItemsResult?> Handle(ListAlbumItemsQuery request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        var album = await _albums.FindByLinkIdAsync(request.LinkId, cancellationToken);
        if (album is null) return null;

        if (album.PasswordHash is not null && !_tokens.Verify(request.UnlockToken, AlbumUnlockSubject.For(album.Id)))
            return new ListAlbumItemsResult(true, [], null);

        int? after = string.IsNullOrEmpty(request.Cursor) ? null : AlbumItemCursor.Decode(request.Cursor);
        var cover = await _items.FindCoverAsync(album.Id, album.CoverBlobRefId, cancellationToken);
        var page = new List<AlbumItem>(request.Limit);
        if (after is null && cover is not null) page.Add(cover);

        var room = request.Limit - page.Count;
        var rows = await _items.ListAsync(album.Id, cover?.Id, after, room + 1, cancellationToken);
        var hasMore = rows.Count > room;
        var taken = rows.Take(room).ToList();
        page.AddRange(taken);

        // The cursor tracks the last NON-cover item (-1 when none yet), so a cover that sits later in upload order skips no item.
        var next = hasMore ? AlbumItemCursor.Encode(taken.Count > 0 ? taken[^1].SortOrder : -1) : null;
        var views = page.Select(i => View(album.Id, i, cover is not null && i.Id == cover.Id)).ToList();
        return new ListAlbumItemsResult(false, views, next);
    }

    private AlbumItemView View(Guid albumId, AlbumItem item, bool isCover)
    {
        var type = item.ContentType ?? string.Empty;
        var hasThumb = type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || type.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
        return new AlbumItemView(item.Id, item.OriginalName, type, item.SizeBytes, isCover, hasThumb ? _minter.MintAlbumThumb(albumId, item.Id) : null);
    }
}
