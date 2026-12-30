using MediatR;
using wa.domain.Transfers;

namespace wa.application.UseCases.Documents;

/// <summary>
/// T-030-01-02 (TA-4.1.4): decodes the cursor, reads limit+1 rows and builds the next cursor from the last returned row.
/// A malformed cursor throws <see cref="CursorFormatException"/>; the endpoint maps it to 400 VALIDATION.
/// </summary>
/// <param name="store">Persistence port for documents.</param>
public sealed class ListMyDocumentsHandler(IDocumentStore store) : IRequestHandler<ListMyDocumentsQuery, ListMyDocumentsResult>
{
    private readonly IDocumentStore _store = store;

    /// <inheritdoc />
    public async Task<ListMyDocumentsResult> Handle(ListMyDocumentsQuery request, CancellationToken cancellationToken)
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
        return new ListMyDocumentsResult(page, next);
    }
}
