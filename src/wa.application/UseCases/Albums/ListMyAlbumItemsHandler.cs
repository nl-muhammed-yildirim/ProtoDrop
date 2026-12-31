using MediatR;
using wa.application.Ports;

namespace wa.application.UseCases.Albums;

/// <summary>
/// T-036-02-02: the owner's page of an album's items. Only the owner reads it, with no password; an unknown album or another user's album fails like an unknown one.
/// The page is the same as the public one: the cover first, then upload order.
/// </summary>
/// <param name="store">Persistence port for the owner check.</param>
/// <param name="items">Read port for album items.</param>
/// <param name="minter">Mints the thumbnail read URLs.</param>
public sealed class ListMyAlbumItemsHandler(IAlbumContributionStore store, IAlbumItemStore items, IAlbumSasMinter minter)
    : IRequestHandler<ListMyAlbumItemsQuery, ListAlbumItemsResult>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly IAlbumItemStore _items = items;
    private readonly IAlbumSasMinter _minter = minter;

    /// <inheritdoc />
    /// <exception cref="AlbumContributionException">Unknown album, or not the owner's.</exception>
    /// <exception cref="wa.domain.Transfers.CursorFormatException">The cursor is not valid.</exception>
    public async Task<ListAlbumItemsResult> Handle(ListMyAlbumItemsQuery request, CancellationToken cancellationToken)
    {
        var album = await AlbumContributionAccess.OwnedAsync(_store, request.AlbumId, request.OwnerId, cancellationToken);
        return await AlbumItemPage.ReadAsync(_items, _minter, album, request.Cursor, request.Limit, cancellationToken);
    }
}
