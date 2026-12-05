using MediatR;

namespace wa.application.UseCases.Collections;

/// <summary>US-027-01 (TA-4.2 #30): the owner's cursor-paged submissions of one collection, newest first; US-027-04 adds the ranked q search and the status filter.</summary>
/// <param name="OwnerId">Id of the signed-in user; must own the collection.</param>
/// <param name="CollectionId">Collection whose entries are listed.</param>
/// <param name="Cursor">Opaque cursor from the previous page; null or empty for the first page.</param>
/// <param name="Limit">Maximum number of rows to return.</param>
/// <param name="Q">US-027-04: raw search text (sender name or email, partial, case-insensitive); null or blank means no search. Over 100 characters is rejected.</param>
/// <param name="Status">US-027-04: <see cref="wa.domain.CollectionEntryStatus"/> byte to keep, or null for every status.</param>
public sealed record ListEntriesQuery(Guid OwnerId, Guid CollectionId, string? Cursor, int Limit, string? Q = null, byte? Status = null) : IRequest<ListEntriesResult?>
{
    /// <summary>Default and maximum page size (TA-4.1.4 pin, same as endpoint 14).</summary>
    public const int PageSize = 25;
}
