using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using wa.application.UseCases.Sso;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-038-04 (FR-038-5): <see cref="ISsoEnforcementLookup"/> over <see cref="WaDbContext"/>, cached per user for the shared limits TTL (TA-3.4, ADR-008).
/// A change of the flag therefore reaches every instance within that window; no cross-instance eviction.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
/// <param name="cache">Process-local cache.</param>
/// <param name="ttl">Cache lifetime; zero or less disables caching.</param>
public sealed class SsoEnforcementLookup(IDbContextFactory<WaDbContext> factory, IMemoryCache cache, TimeSpan ttl) : ISsoEnforcementLookup
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;
    private readonly IMemoryCache _cache = cache;
    private readonly TimeSpan _ttl = ttl;

    /// <inheritdoc />
    public async Task<SsoEnforcement?> FindAsync(Guid userId, CancellationToken ct)
    {
        if (_ttl <= TimeSpan.Zero) return await QueryAsync(userId, ct);
        var key = "sso-enf:" + userId.ToString("n");
        if (_cache.TryGetValue(key, out SsoEnforcement? hit)) return hit; // null results are cached as well
        var found = await QueryAsync(userId, ct);
        _cache.Set(key, found, _ttl);
        return found;
    }

    private async Task<SsoEnforcement?> QueryAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await (from u in db.Set<AppUser>().AsNoTracking()
                      where u.Id == userId && u.PrimaryOrgId != null
                      join m in db.Set<OrgMember>().AsNoTracking() on new { Org = u.PrimaryOrgId!.Value, User = u.Id } equals new { Org = m.OrganizationId, User = m.AppUserId }
                      where m.LeftAtUtc == null
                      join i in db.Set<IdpConfig>().AsNoTracking() on m.OrganizationId equals i.OrganizationId
                      where i.Provider == IdpProvider.EntraOidc && i.Enforced
                      join o in db.Set<Organization>().AsNoTracking() on m.OrganizationId equals o.Id
                      select new SsoEnforcement(o.Id, o.Slug, m.Role)).FirstOrDefaultAsync(ct);
    }
}
