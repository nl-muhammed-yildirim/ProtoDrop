using MediatR;
using wa.application.Ports;
using wa.application.UseCases.Transfers;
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

        return await AlbumItemPage.ReadAsync(_items, _minter, album, request.Cursor, request.Limit, cancellationToken);
    }
}
