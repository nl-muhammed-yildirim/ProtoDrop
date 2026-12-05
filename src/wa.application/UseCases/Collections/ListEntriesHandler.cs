using MediatR;
using wa.domain.Transfers;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-027-01 (TA-4.2 #30): decodes the cursor and asks the store for the owner's page.
/// US-027-04: normalises <c>q</c> (too long throws <see cref="SearchTermTooLongException"/> → 400 Q_TOO_LONG) and binds a search cursor to its term.
/// A malformed cursor, a cursor for another term or a plain cursor sent with a term throws <see cref="CursorFormatException"/>, which the endpoint maps to 400 VALIDATION.
/// </summary>
/// <param name="entries">Store that reads the owner's collection entries.</param>
public sealed class ListEntriesHandler(ICollectionEntryStore entries) : IRequestHandler<ListEntriesQuery, ListEntriesResult?>
{
    private readonly ICollectionEntryStore _entries = entries;

    /// <inheritdoc />
    public async Task<ListEntriesResult?> Handle(ListEntriesQuery request, CancellationToken cancellationToken)
    {
        var term = SearchTerm.Normalize(request.Q);
        int? afterRank = null;
        DateTime? afterUtc = null;
        Guid? afterIdExcluded = null;
        if (!string.IsNullOrEmpty(request.Cursor))
        {
            if (term is null)
            {
                (afterUtc, afterIdExcluded) = CursorCodec.Decode(request.Cursor);
            }
            else
            {
                var decoded = SearchCursorCodec.Decode(request.Cursor);
                if (!string.Equals(decoded.Term, term, StringComparison.Ordinal))
                    throw new CursorFormatException("cursor belongs to a different search.");
                afterRank = decoded.Rank;
                afterUtc = decoded.CreatedAtUtc;
                afterIdExcluded = decoded.Id;
            }
        }

        return await _entries.ListOwnedAsync(request.OwnerId, request.CollectionId, term, request.Status, afterRank, afterUtc, afterIdExcluded, request.Limit, cancellationToken);
    }
}
