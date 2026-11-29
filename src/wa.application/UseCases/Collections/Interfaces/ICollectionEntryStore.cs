namespace wa.application.UseCases.Collections;

/// <summary>Owner-side read port for a collection's submissions (US-027-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface ICollectionEntryStore
{
    /// <summary>Reads the collection header, the entry total and one keyset page of entries (CreatedAtUtc DESC, Id DESC).</summary>
    /// <param name="ownerId">The signed-in owner.</param>
    /// <param name="collectionId">The collection to read.</param>
    /// <param name="afterUtc">Cursor timestamp; null for the first page.</param>
    /// <param name="afterIdExcluded">Cursor id; rows at or after it are skipped.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The page, or null when the collection does not exist or is not this owner's.</returns>
    Task<ListEntriesResult?> ListOwnedAsync(Guid ownerId, Guid collectionId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct);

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
