using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>US-040-02: <see cref="IOrgInviteEmailStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class OrgInviteEmailStore(IDbContextFactory<WaDbContext> factory) : IOrgInviteEmailStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<OrgInviteEmailContext?> GetAsync(Guid inviteId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await (
            from t in db.Set<AuthToken>().AsNoTracking()
            join o in db.Set<Organization>().AsNoTracking() on t.OrganizationId equals o.Id
            where t.Id == inviteId && t.Purpose == AuthToken.OrgInvitePurpose
            select new OrgInviteEmailContext(
                t.Email, o.Name, t.ExpiresAtUtc, t.RedeemedAtUtc,
                (from a in db.Set<OrgAuditEntry>().AsNoTracking()
                 join u in db.Set<AppUser>().AsNoTracking() on a.ActorAppUserId equals u.Id
                 where a.OrganizationId == o.Id && a.Action == OrgAuditEntry.MemberInvitedAction && a.EntityId == t.Id
                 select u.Email).FirstOrDefault()))
            .FirstOrDefaultAsync(ct);
    }
}
