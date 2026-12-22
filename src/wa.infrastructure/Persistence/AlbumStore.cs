using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-034-01: <see cref="IAlbumStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class AlbumStore(IDbContextFactory<WaDbContext> factory) : IAlbumStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Album>().AsNoTracking().AnyAsync(a => a.LinkId == linkId, ct);
    }

    /// <inheritdoc />
    public async Task AddAsync(Album album, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        db.Set<Album>().Add(album);
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task<List<Album>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Album>().AsNoTracking()
            .Where(a => a.OwnerAppUserId == ownerId)
            .Where(a => afterUtc == null || a.CreatedAtUtc < afterUtc.Value || (a.CreatedAtUtc == afterUtc.Value && a.Id < afterIdExcluded!.Value))
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .Take(take)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<Album?> FindByLinkIdAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Album>().AsNoTracking().FirstOrDefaultAsync(a => a.LinkId == linkId, ct);
    }
}
