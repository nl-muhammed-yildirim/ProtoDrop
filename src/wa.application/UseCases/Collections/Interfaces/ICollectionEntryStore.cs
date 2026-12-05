namespace wa.application.UseCases.Collections;

/// <summary>Owner-side read port for a collection's submissions (US-027-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface ICollectionEntryStore
{
    /// <summary>
    /// Reads the collection header, the unfiltered entry total and one keyset page of entries. Without a term the page is newest first
    /// (CreatedAtUtc DESC, Id DESC); with a term it is the ranked search (rank DESC, CreatedAtUtc DESC, Id DESC) and the cursor carries the term (US-027-04).
    /// </summary>
    /// <param name="ownerId">The signed-in owner.</param>
    /// <param name="collectionId">The collection to read.</param>
    /// <param name="term">Normalized search term; null for the plain list.</param>
    /// <param name="status">Only entries with this status byte; null for every status.</param>
    /// <param name="afterRank">Search cursor rank; null for the first page or the plain list.</param>
    /// <param name="afterUtc">Cursor timestamp; null for the first page.</param>
    /// <param name="afterIdExcluded">Cursor id; rows at or after it are skipped.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The page, or null when the collection does not exist or is not this owner's.</returns>
    Task<ListEntriesResult?> ListOwnedAsync(Guid ownerId, Guid collectionId, string? term, byte? status, int? afterRank, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct);

    /// <summary>
    /// US-027-03: sets one entry's status. Checks ownership, reads the entry under a row lock, applies <see cref="wa.domain.Collections.EntryStatusRules"/>
    /// and stores the change only when the decision is Apply (DoneAtUtc is set when the target is Done).
    /// </summary>
    /// <param name="ownerId">The signed-in owner.</param>
    /// <param name="collectionId">The collection the entry must belong to.</param>
    /// <param name="entryId">The entry to change.</param>
    /// <param name="to">The requested <see cref="wa.domain.CollectionEntryStatus"/> byte.</param>
    /// <param name="nowUtc">Instant stored as DoneAtUtc when the target is Done.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The previous status and decision, or null when the entry does not exist or is not this owner's.</returns>
    Task<EntryStatusChange?> SetStatusAsync(Guid ownerId, Guid collectionId, Guid entryId, byte to, DateTime nowUtc, CancellationToken ct);
}
