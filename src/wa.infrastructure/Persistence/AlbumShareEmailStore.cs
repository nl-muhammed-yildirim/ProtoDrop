using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>US-035-01: <see cref="IAlbumShareEmailStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class AlbumShareEmailStore(IDbContextFactory<WaDbContext> factory) : IAlbumShareEmailStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<AlbumShareEmailContext?> GetAsync(Guid albumId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await (
            from a in db.Set<Album>().AsNoTracking()
            join u in db.Set<AppUser>().AsNoTracking() on a.OwnerAppUserId equals u.Id
            where a.Id == albumId
            select new AlbumShareEmailContext(a.Title, a.LinkId, u.Email, u.DisplayName, a.OwnerAppUserId))
            .FirstOrDefaultAsync(ct);
    }
}
