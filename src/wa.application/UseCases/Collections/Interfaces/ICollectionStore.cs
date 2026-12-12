using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>Persistence port for <see cref="Collection"/> rows (US-025-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface ICollectionStore
{
    /// <summary>Checks whether a collection with this link ID already exists.</summary>
    /// <param name="linkId">The candidate 8-char link ID.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when the link ID is taken.</returns>
    Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct);

    /// <summary>Inserts a new collection row.</summary>
    /// <param name="collection">The collection to store.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the row is saved.</returns>
    Task AddAsync(Collection collection, CancellationToken ct);

    /// <summary>Reads a collection by its public link ID.</summary>
    /// <param name="linkId">The 8-char link ID.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The collection, or null when none matches.</returns>
    Task<Collection?> FindByLinkIdAsync(string linkId, CancellationToken ct);

    /// <summary>
    /// US-028-03 (FR-028-4): sets an owned collection that is not Open back to Open under a row lock, clears ClosedAtUtc and replaces the due date.
    /// A null date removes the old one, so the timer skips the collection (FR-028-5). An already Open collection is left untouched.
    /// </summary>
    /// <param name="ownerId">The signed-in owner.</param>
    /// <param name="collectionId">The collection to re-open.</param>
    /// <param name="newDueAtUtc">The new future due instant (UTC); null for no due date.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The status before the call and the stored due date after it, or null when the collection does not exist or is not this owner's.</returns>
    Task<CollectionReopening?> ReopenAsync(Guid ownerId, Guid collectionId, DateTime? newDueAtUtc, CancellationToken ct);
}
