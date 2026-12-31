using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Sso;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-038-01 (FR-038-1, FR-038-5): <see cref="IIdpConfigStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// Every save and delete writes its <c>sso.config_changed</c> audit row in the same transaction. No secret is stored.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class IdpConfigStore(IDbContextFactory<WaDbContext> factory) : IIdpConfigStore
{
    private const string InsertAudit =
        "INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) " +
        "VALUES (@org, @actor, @email, @action, @etype, @eid, @ip, SYSUTCDATETIME(), @details)";

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<IReadOnlyList<IdpConfigSummary>> ListAsync(Guid orgId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var rows = await db.Set<IdpConfig>().AsNoTracking().Where(i => i.OrganizationId == orgId).OrderBy(i => i.Provider)
            .Select(i => new IdpConfigSummary(i.Provider, i.TenantId, i.ClientId, i.Enforced, i.CreatedAtUtc) { RequiredGroup = i.RequiredGroup }).ToListAsync(ct);
        return rows;
    }

    /// <inheritdoc />
    /// <remarks>The (organization, provider) key range is read under UPDLOCK, HOLDLOCK, so two parallel saves serialise. The timestamps use the database clock.</remarks>
    public async Task<IdpConfigSummary> SaveAsync(Guid orgId, byte provider, string tenantId, string clientId, Guid actorId, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await db.Set<IdpConfig>()
            .FromSqlRaw("SELECT * FROM [IdpConfig] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] = {0} AND [Provider] = {1}", orgId, provider)
            .FirstOrDefaultAsync(ct);
        string change;
        if (row is null)
        {
            change = "connected";
            row = new IdpConfig
            {
                Id = Guid.NewGuid(),
                OrganizationId = orgId,
                Provider = provider,
                TenantId = tenantId,
                ClientId = clientId,
                Enforced = false,
                CreatedAtUtc = DateTime.SpecifyKind(await DbNowAsync(db, ct), DateTimeKind.Unspecified),
            };
            db.Set<IdpConfig>().Add(row);
        }
        else
        {
            change = "updated";
            row.TenantId = tenantId;
            row.ClientId = clientId;
        }

        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, actorId, row.Id, ipHash, provider, change, tenantId, clientId, ct);
        await tx.CommitAsync(ct);
        return new IdpConfigSummary(row.Provider, row.TenantId, row.ClientId, row.Enforced, row.CreatedAtUtc) { RequiredGroup = row.RequiredGroup };
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid orgId, byte provider, Guid actorId, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await db.Set<IdpConfig>()
            .FromSqlRaw("SELECT * FROM [IdpConfig] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] = {0} AND [Provider] = {1}", orgId, provider)
            .FirstOrDefaultAsync(ct);
        if (row is null) return false; // rolled back on dispose
        db.Set<IdpConfig>().Remove(row);
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, actorId, row.Id, ipHash, provider, "removed", row.TenantId, row.ClientId, ct, row.Enforced);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <inheritdoc />
    public async Task<IdpConfigSummary?> SetEnforcedAsync(Guid orgId, byte provider, bool enforced, Guid actorId, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await db.Set<IdpConfig>()
            .FromSqlRaw("SELECT * FROM [IdpConfig] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] = {0} AND [Provider] = {1}", orgId, provider)
            .FirstOrDefaultAsync(ct);
        if (row is null) return null; // rolled back on dispose
        row.Enforced = enforced;
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, actorId, row.Id, ipHash, provider, enforced ? "enforced" : "unenforced", row.TenantId, row.ClientId, ct, enforced);
        await tx.CommitAsync(ct);
        return new IdpConfigSummary(row.Provider, row.TenantId, row.ClientId, row.Enforced, row.CreatedAtUtc) { RequiredGroup = row.RequiredGroup };
    }

    /// <inheritdoc />
    public async Task<IdpConfigSummary?> SetRequiredGroupAsync(Guid orgId, byte provider, string? requiredGroup, Guid actorId, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await db.Set<IdpConfig>()
            .FromSqlRaw("SELECT * FROM [IdpConfig] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] = {0} AND [Provider] = {1}", orgId, provider)
            .FirstOrDefaultAsync(ct);
        if (row is null) return null; // rolled back on dispose
        row.RequiredGroup = requiredGroup;
        await db.SaveChangesAsync(ct);
        var details = JsonSerializer.Serialize(new { provider, change = requiredGroup is null ? "group_cleared" : "group_set", requiredGroup });
        await InsertAuditAsync(db, orgId, actorId, null, OrgAuditEntry.SsoConfigChangedAction, OrgAuditEntry.IdpConfigEntityType, row.Id, ipHash, details, ct);
        await tx.CommitAsync(ct);
        return new IdpConfigSummary(row.Provider, row.TenantId, row.ClientId, row.Enforced, row.CreatedAtUtc) { RequiredGroup = row.RequiredGroup };
    }

    /// <inheritdoc />
    public async Task WriteSsoLoginDeniedAsync(Guid orgId, string? email, string requiredGroup, string reason, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var details = JsonSerializer.Serialize(new { provider = "entra", requiredGroup, reason });
        await InsertAuditAsync(db, orgId, null, email, OrgAuditEntry.SsoLoginDeniedAction, OrgAuditEntry.SsoEntityType, null, ipHash, details, ct);
    }

    /// <inheritdoc />
    public async Task<int> CountLinkedMembersAsync(Guid orgId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var prefix = orgId.ToString("n") + ":";
        return await (from m in db.Set<OrgMember>().AsNoTracking()
                      where m.OrganizationId == orgId && m.LeftAtUtc == null
                      join u in db.Set<AppUser>().AsNoTracking() on m.AppUserId equals u.Id
                      where u.DeletedAtUtc == null && u.ExternalId != null && u.ExternalId.StartsWith(prefix)
                      select u.Id).CountAsync(ct);
    }

    /// <inheritdoc />
    public async Task<int> CountUnlinkedMembersAsync(Guid orgId, bool excludeAdmins, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var prefix = orgId.ToString("n") + ":";
        return await (from m in db.Set<OrgMember>().AsNoTracking()
                      where m.OrganizationId == orgId && m.LeftAtUtc == null && (!excludeAdmins || m.Role != OrgMemberRole.OrgAdmin)
                      join u in db.Set<AppUser>().AsNoTracking() on m.AppUserId equals u.Id
                      where u.DeletedAtUtc == null && (u.ExternalId == null || !u.ExternalId.StartsWith(prefix))
                      select u.Id).CountAsync(ct);
    }

    /// <inheritdoc />
    public async Task<OidcLoginConfig?> FindOidcBySlugAsync(string slug, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await (from o in db.Set<Organization>().AsNoTracking()
                      where o.Slug == slug
                      join i in db.Set<IdpConfig>().AsNoTracking() on o.Id equals i.OrganizationId
                      where i.Provider == IdpProvider.EntraOidc && i.TenantId != null && i.ClientId != null
                      select new OidcLoginConfig(o.Id, o.Slug, i.TenantId!, i.ClientId!) { RequiredGroup = i.RequiredGroup }).FirstOrDefaultAsync(ct);
    }

    private static async Task<DateTime> DbNowAsync(WaDbContext db, CancellationToken ct) =>
        await db.Database.SqlQueryRaw<DateTime>("SELECT SYSUTCDATETIME() AS [Value]").FirstAsync(ct);

    private static async Task WriteAuditAsync(WaDbContext db, Guid orgId, Guid actorId, Guid entityId, string? ipHash, byte provider, string change, string? tenantId, string? clientId, CancellationToken ct, bool? enforced = null)
    {
        var details = enforced is null
            ? JsonSerializer.Serialize(new { provider, change, tenantId, clientId })
            : JsonSerializer.Serialize(new { provider, change, tenantId, clientId, enforced });
        await InsertAuditAsync(db, orgId, actorId, null, OrgAuditEntry.SsoConfigChangedAction, OrgAuditEntry.IdpConfigEntityType, entityId, ipHash, details, ct);
    }

    private static async Task InsertAuditAsync(WaDbContext db, Guid orgId, Guid? actorId, string? actorEmail, string action, string entityType, Guid? entityId, string? ipHash, string details, CancellationToken ct)
    {
        object[] parameters =
        [
            new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = orgId },
            new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = (object?)actorId ?? DBNull.Value },
            new SqlParameter("@email", SqlDbType.VarChar, OrgAuditEntry.ActorEmailMaxLength) { Value = (object?)actorEmail ?? DBNull.Value },
            new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = action },
            new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = entityType },
            new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = (object?)entityId ?? DBNull.Value },
            new SqlParameter("@ip", SqlDbType.VarChar, OrgAuditEntry.HashMaxLength) { Value = (object?)ipHash ?? DBNull.Value },
            new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = details },
        ];
        await db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);
    }
}
