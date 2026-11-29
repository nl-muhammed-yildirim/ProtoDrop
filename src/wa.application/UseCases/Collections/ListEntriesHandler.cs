using MediatR;
using wa.domain.Transfers;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-027-01 (TA-4.2 #30): decodes the cursor and asks the store for the owner's page.
/// A malformed cursor throws <see cref="CursorFormatException"/>, which the endpoint maps to 400 VALIDATION.
/// </summary>
/// <param name="entries">Store that reads the owner's collection entries.</param>
public sealed class ListEntriesHandler(ICollectionEntryStore entries) : IRequestHandler<ListEntriesQuery, ListEntriesResult?>
{
    private readonly ICollectionEntryStore _entries = entries;

    /// <inheritdoc />
    public async Task<ListEntriesResult?> Handle(ListEntriesQuery request, CancellationToken cancellationToken)
    {
        DateTime? afterUtc = null;
        Guid? afterIdExcluded = null;
        if (!string.IsNullOrEmpty(request.Cursor))
        {
            (afterUtc, afterIdExcluded) = CursorCodec.Decode(request.Cursor);
        }

        return await _entries.ListOwnedAsync(request.OwnerId, request.CollectionId, afterUtc, afterIdExcluded, request.Limit, cancellationToken);
    }
}
