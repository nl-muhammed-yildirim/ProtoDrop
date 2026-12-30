using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>Read port for the items of an album (US-036-02). Implemented in wa.infrastructure.Persistence.</summary>
public interface IAlbumItemStore
{
    /// <summary>Finds the cover item: the item whose blob reference is the album's cover, else the item with the lowest sort order.</summary>
    /// <param name="albumId">The album.</param>
    /// <param name="coverBlobRefId">The album's <c>CoverBlobRefId</c>; null when none is set.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The cover item, or null when the album has no items.</returns>
    Task<AlbumItem?> FindCoverAsync(Guid albumId, Guid? coverBlobRefId, CancellationToken ct);

    /// <summary>Finds the cover item of each album in one read (T-034-01-02): the same rule as <see cref="FindCoverAsync"/>, for a page of albums.</summary>
    /// <param name="albums">The albums of one page; their <c>Id</c> and <c>CoverBlobRefId</c> are used.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The cover item per album id; an album without items has no entry.</returns>
    Task<IReadOnlyDictionary<Guid, AlbumItem>> FindCoversAsync(IReadOnlyCollection<Album> albums, CancellationToken ct);

    /// <summary>Reads items in upload order (<c>SortOrder</c> ascending).</summary>
    /// <param name="albumId">The album.</param>
    /// <param name="excludeItemId">An item to leave out (the cover); null to keep all.</param>
    /// <param name="afterSortOrder">SortOrder of the last item of the previous page; null for the first page.</param>
    /// <param name="take">Number of rows to read (page size plus one, for next-page detection).</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Up to <paramref name="take"/> items.</returns>
    Task<List<AlbumItem>> ListAsync(Guid albumId, Guid? excludeItemId, int? afterSortOrder, int take, CancellationToken ct);

    /// <summary>Finds one item of an album by id (US-036-03).</summary>
    /// <param name="albumId">The album the item must belong to.</param>
    /// <param name="itemId">The item id.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The item, or null when it does not exist or belongs to another album.</returns>
    Task<AlbumItem?> FindAsync(Guid albumId, Guid itemId, CancellationToken ct);
}
