using MediatR;
using wa.domain.Transfers;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-034-01 (TA-4.1.4): decodes the cursor, reads limit+1 rows and builds the next cursor from the last returned row.
/// A malformed cursor throws <see cref="CursorFormatException"/>; the endpoint maps it to 400 VALIDATION.
/// </summary>
/// <param name="store">Persistence port for albums.</param>
/// <param name="contributions">Source of the item count and size of each album.</param>
public sealed class ListMyAlbumsHandler(IAlbumStore store, IAlbumContributionStore contributions) : IRequestHandler<ListMyAlbumsQuery, ListMyAlbumsResult>
{
    private readonly IAlbumStore _store = store;
    private readonly IAlbumContributionStore _contributions = contributions;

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
        var items = page.Select(a =>
        {
            var t = totals.GetValueOrDefault(a.Id);
            return new MyAlbumRow(a.Id, a.LinkId, a.Title, t.ItemCount, t.SizeBytes, a.MaxSizeBytes, a.Status, a.CreatedAtUtc);
        }).ToList();
        return new ListMyAlbumsResult(items, next);
    }
}
