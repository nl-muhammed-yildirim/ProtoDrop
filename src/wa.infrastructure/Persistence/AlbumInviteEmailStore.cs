using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>US-036-01: <see cref="IAlbumInviteEmailStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class AlbumInviteEmailStore(IDbContextFactory<WaDbContext> factory) : IAlbumInviteEmailStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<AlbumInviteEmailContext?> GetAsync(Guid tokenId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await (
            from t in db.Set<ContributorToken>().AsNoTracking()
            join a in db.Set<Album>().AsNoTracking() on t.AlbumId equals a.Id
            join u in db.Set<AppUser>().AsNoTracking() on a.OwnerAppUserId equals u.Id
            where t.Id == tokenId
            select new AlbumInviteEmailContext(a.Title, a.LinkId, u.Email, a.Status, t.ExpiresAtUtc, t.RevokedAtUtc != null))
            .FirstOrDefaultAsync(ct);
    }
}
