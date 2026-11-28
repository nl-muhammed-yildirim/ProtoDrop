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
}
