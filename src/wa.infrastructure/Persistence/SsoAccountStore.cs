using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Sso;
using wa.domain;
using wa.domain.Scim;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-038-02 (FR-038-2, D-44, D7, D8): <see cref="ISsoAccountStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// Every write is one transaction with the same row-locking idiom as <see cref="OrgMemberStore"/>.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class SsoAccountStore(IDbContextFactory<WaDbContext> factory) : ISsoAccountStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<AppUser?> FindByExternalIdAsync(string externalId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<AppUser>().AsNoTracking().FirstOrDefaultAsync(u => u.ExternalId == externalId, ct);
    }

    /// <inheritdoc />
    /// <remarks>The account row is read under UPDLOCK, ROWLOCK; the duplicate check reads the external-id key range under UPDLOCK, HOLDLOCK, so two accounts can never take the same id.</remarks>
    public async Task<SsoLinkResult> LinkAsync(Guid userId, Guid orgId, string externalId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var user = await db.Set<AppUser>()
            .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [DeletedAtUtc] IS NULL", userId)
            .FirstOrDefaultAsync(ct);
        if (user is null) return new SsoLinkResult(SsoLinkOutcome.NotFound);
        if (!user.EmailConfirmed) return new SsoLinkResult(SsoLinkOutcome.Unconfirmed);
        if (user.ExternalId is not null)
            return new SsoLinkResult(string.Equals(user.ExternalId, externalId, StringComparison.Ordinal) ? SsoLinkOutcome.AlreadyLinked : SsoLinkOutcome.Conflict);

        var taken = await db.Set<AppUser>()
            .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, HOLDLOCK) WHERE [ExternalId] = {0} AND [Id] <> {1}", externalId, userId)
            .AsNoTracking()
            .AnyAsync(ct);
        if (taken) return new SsoLinkResult(SsoLinkOutcome.Conflict);

        user.ExternalId = externalId;
        user.PrimaryOrgId ??= orgId; // first-org-wins (EC-040-1)
        var member = await db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == orgId && m.AppUserId == userId, ct);
        if (!member)
        {
            db.Set<OrgMember>().Add(new OrgMember
            {
                OrganizationId = orgId,
                AppUserId = userId,
                Role = OrgMemberRole.Member,
                JoinedAtUtc = nowUtc
            });
        }

        await db.SaveChangesAsync(ct);

        // US-039-01 (D-50 A): a pending SCIM resource for this address, active or not, now has its account and ends up linked.
        // An inactive one ends the membership now.
        var scimDeactivated = await ScimUserStore.ApplyToJoinedMemberAsync(db, orgId, user, nowUtc, ct);
        await tx.CommitAsync(ct);
        return new SsoLinkResult(SsoLinkOutcome.Linked, scimDeactivated);
    }

    /// <inheritdoc />
    public async Task<bool> LinkScimProvisionedAsync(Guid userId, Guid orgId, string externalId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var user = await db.Set<AppUser>()
            .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [DeletedAtUtc] IS NULL AND [DeprovisionedAtUtc] IS NULL", userId)
            .FirstOrDefaultAsync(ct);
        if (user is null || user.ProvisioningSource != ProvisioningSource.Scim || user.PrimaryOrgId != orgId || user.ExternalId is not null) return false;

        var scim = await db.Set<ScimUser>()
            .FromSqlRaw("SELECT * FROM [ScimUser] WITH (UPDLOCK, ROWLOCK) WHERE [OrganizationId] = {0} AND [AppUserId] = {1} AND [Ownership] = {2} AND [Active] = 1", orgId, userId, ScimOwnership.Created)
            .FirstOrDefaultAsync(ct);
        if (scim is null) return false;

        var taken = await db.Set<AppUser>()
            .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, HOLDLOCK) WHERE [ExternalId] = {0} AND [Id] <> {1}", externalId, userId)
            .AsNoTracking()
            .AnyAsync(ct);
        if (taken) return false;

        user.ExternalId = externalId;
        user.EmailConfirmed = true;
        scim.UpdatedAtUtc = nowUtc;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <inheritdoc />
    public async Task<SsoJitResult> CreateJitAsync(AppUser user, Guid orgId, DateTime nowUtc, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Set<AppUser>().Add(user);
        db.Set<OrgMember>().Add(new OrgMember
        {
            OrganizationId = orgId,
            AppUserId = user.Id,
            Role = OrgMemberRole.Member,
            JoinedAtUtc = nowUtc
        });
        try
        {
            await db.SaveChangesAsync(ct); // one transaction: the account and its membership, or neither
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2627 or 2601 })
        {
            return new SsoJitResult(false); // UQ_AppUser_Email: another request created the account first
        }

        // US-039-01: a pending SCIM resource for this address now has its account. An inactive one ends the membership now.
        var scimDeactivated = await ScimUserStore.ApplyToJoinedMemberAsync(db, orgId, user, nowUtc, ct);
        await tx.CommitAsync(ct);
        return new SsoJitResult(true, scimDeactivated);
    }
}
