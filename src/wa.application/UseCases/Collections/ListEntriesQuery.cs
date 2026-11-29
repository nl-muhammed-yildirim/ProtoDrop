using MediatR;

namespace wa.application.UseCases.Collections;

/// <summary>US-027-01 (TA-4.2 #30): the owner's cursor-paged submissions of one collection, newest first.</summary>
/// <param name="OwnerId">Id of the signed-in user; must own the collection.</param>
/// <param name="CollectionId">Collection whose entries are listed.</param>
/// <param name="Cursor">Opaque cursor from the previous page; null or empty for the first page.</param>
/// <param name="Limit">Maximum number of rows to return.</param>
public sealed record ListEntriesQuery(Guid OwnerId, Guid CollectionId, string? Cursor, int Limit) : IRequest<ListEntriesResult?>
{
    /// <summary>Default and maximum page size (TA-4.1.4 pin, same as endpoint 14).</summary>
    public const int PageSize = 25;
}
