using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-036-02: <see cref="IAlbumItemStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// Reads use the <c>IX_AlbumItem_Album (AlbumId, SortOrder)</c> index.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class AlbumItemStore(IDbContextFactory<WaDbContext> factory) : IAlbumItemStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<AlbumItem?> FindCoverAsync(Guid albumId, Guid? coverBlobRefId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var items = db.Set<AlbumItem>().AsNoTracking().Where(i => i.AlbumId == albumId);
        if (coverBlobRefId is { } blobRefId)
        {
            var cover = await items.FirstOrDefaultAsync(i => i.BlobRefId == blobRefId, ct);
            if (cover is not null) return cover;
        }

        return await items.OrderBy(i => i.SortOrder).FirstOrDefaultAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, AlbumItem>> FindCoversAsync(IReadOnlyCollection<Album> albums, CancellationToken ct)
    {
        var covers = new Dictionary<Guid, AlbumItem>();
        if (albums.Count == 0) return covers;
        await using var db = await _factory.CreateDbContextAsync(ct);
        var items = db.Set<AlbumItem>().AsNoTracking();

        // 1. The chosen cover, where it still is an item of its album (EC-034-3: a deleted cover falls back below).
        var chosen = albums.Where(a => a.CoverBlobRefId is not null).ToDictionary(a => a.Id, a => a.CoverBlobRefId!.Value);
        if (chosen.Count > 0)
        {
            var albumIds = chosen.Keys.ToList();
            var blobIds = chosen.Values.Distinct().ToList();
            var hits = await items.Where(i => albumIds.Contains(i.AlbumId) && blobIds.Contains(i.BlobRefId)).OrderBy(i => i.SortOrder).ToListAsync(ct);
            foreach (var hit in hits)
            {
                if (chosen.TryGetValue(hit.AlbumId, out var blobId) && blobId == hit.BlobRefId) covers.TryAdd(hit.AlbumId, hit);
            }
        }

        // 2. Else the first item (lowest SortOrder) of each remaining album.
        var rest = albums.Select(a => a.Id).Where(id => !covers.ContainsKey(id)).ToList();
        if (rest.Count > 0)
        {
            var firsts = await items
                .Where(i => rest.Contains(i.AlbumId) && i.SortOrder == db.Set<AlbumItem>().Where(j => j.AlbumId == i.AlbumId).Min(j => j.SortOrder))
                .ToListAsync(ct);
            foreach (var first in firsts.OrderBy(i => i.Id)) covers.TryAdd(first.AlbumId, first);
        }

        return covers;
    }

    /// <inheritdoc />
    public async Task<List<AlbumItem>> ListAsync(Guid albumId, Guid? excludeItemId, int? afterSortOrder, int take, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<AlbumItem>().AsNoTracking()
            .Where(i => i.AlbumId == albumId)
            .Where(i => excludeItemId == null || i.Id != excludeItemId.Value)
            .Where(i => afterSortOrder == null || i.SortOrder > afterSortOrder.Value)
            .OrderBy(i => i.SortOrder)
            .Take(take)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<AlbumItem?> FindAsync(Guid albumId, Guid itemId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<AlbumItem>().AsNoTracking()
            .FirstOrDefaultAsync(i => i.AlbumId == albumId && i.Id == itemId, ct);
    }
}
