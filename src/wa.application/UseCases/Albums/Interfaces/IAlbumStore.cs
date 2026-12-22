using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>Persistence port for <see cref="Album"/> rows (US-034-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface IAlbumStore
{
    /// <summary>Checks whether an album with this link ID already exists.</summary>
    /// <param name="linkId">The candidate 8-char link ID.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when the link ID is taken.</returns>
    Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct);

    /// <summary>Inserts a new album row.</summary>
    /// <param name="album">The album to store.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the row is saved.</returns>
    Task AddAsync(Album album, CancellationToken ct);

    /// <summary>Reads one page of an owner's albums, newest first (TA-4.1.4 keyset on CreatedAtUtc, Id).</summary>
    /// <param name="ownerId">The signed-in owner.</param>
    /// <param name="afterUtc">CreatedAtUtc of the last row of the previous page; null for the first page.</param>
    /// <param name="afterIdExcluded">Id of the last row of the previous page; set together with <paramref name="afterUtc"/>.</param>
    /// <param name="take">Number of rows to read (page size plus one, for next-page detection).</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Up to <paramref name="take"/> albums.</returns>
    Task<List<Album>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct);

    /// <summary>Reads an album by its public link ID.</summary>
    /// <param name="linkId">The 8-char link ID.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The album, or null when no album has this link ID.</returns>
    Task<Album?> FindByLinkIdAsync(string linkId, CancellationToken ct);
}
