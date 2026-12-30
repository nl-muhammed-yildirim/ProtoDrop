using MediatR;
using wa.application.Ports;
using wa.domain.Transfers;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-034-01 (TA-4.1.4): decodes the cursor, reads limit+1 rows and builds the next cursor from the last returned row.
/// A malformed cursor throws <see cref="CursorFormatException"/>; the endpoint maps it to 400 VALIDATION.
/// Each row carries the cover thumbnail URL (T-034-01-02, EC-034-3); the covers of the page are read in one store call.
/// </summary>
/// <param name="store">Persistence port for albums.</param>
/// <param name="contributions">Source of the item count and size of each album.</param>
/// <param name="items">Read port for album items; finds the cover of each album.</param>
/// <param name="minter">Mints the cover thumbnail read URLs.</param>
public sealed class ListMyAlbumsHandler(IAlbumStore store, IAlbumContributionStore contributions, IAlbumItemStore items, IAlbumSasMinter minter) : IRequestHandler<ListMyAlbumsQuery, ListMyAlbumsResult>
{
    private readonly IAlbumStore _store = store;
    private readonly IAlbumContributionStore _contributions = contributions;
    private readonly IAlbumItemStore _items = items;
    private readonly IAlbumSasMinter _minter = minter;

    /// <inheritdoc />
    public async Task<ListMyAlbumsResult> Handle(ListMyAlbumsQuery request, CancellationToken cancellationToken)
    {
        DateTime? afterUtc = null;
        Guid? afterId = null;
        if (!string.IsNullOrEmpty(request.After))
        {
            var (createdAtUtc, id) = CursorCodec.Decode(request.After);
            afterUtc = createdAtUtc;
            afterId = id;
        }

        var rows = await _store.ListByOwnerAsync(request.OwnerId, afterUtc, afterId, request.Limit + 1, cancellationToken);
        var page = rows.Take(request.Limit).ToList();
        var next = rows.Count > request.Limit ? CursorCodec.Encode(page[^1].CreatedAtUtc, page[^1].Id) : null;

        // An album without items has no totals entry: it reports 0 / 0.
        var totals = await _contributions.GetTotalsAsync(page.Select(a => a.Id).ToList(), cancellationToken);
        var covers = await _items.FindCoversAsync(page, cancellationToken);
        var views = page.Select(a =>
        {
            var t = totals.GetValueOrDefault(a.Id);
            var thumb = covers.TryGetValue(a.Id, out var cover) ? AlbumItemThumb.UrlOrNull(_minter, a.Id, cover) : null;
            return new MyAlbumRow(a.Id, a.LinkId, a.Title, t.ItemCount, t.SizeBytes, a.MaxSizeBytes, a.Status, a.CreatedAtUtc, thumb);
        }).ToList();
        return new ListMyAlbumsResult(views, next);
    }
}
