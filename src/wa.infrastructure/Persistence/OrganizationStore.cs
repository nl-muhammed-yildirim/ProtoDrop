using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-040-01 (create, list, rename #58): <see cref="IOrganizationStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// The org audit rows are insert-only: this store never updates or deletes them.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class OrganizationStore(IDbContextFactory<WaDbContext> factory) : IOrganizationStore
{
    private const string InsertAudit =
        "INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) " +
        "VALUES (@org, @actor, NULL, @action, @etype, @eid, @ip, SYSUTCDATETIME(), @details)";

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    /// <remarks>The user row is read under UPDLOCK, ROWLOCK, so two creates by one user serialise and the second sees the first membership.</remarks>
    public async Task<OrgCreateOutcome> CreateAsync(OrganizationDraft draft, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var userId = draft.Admin.AppUserId;
            var user = await db.Set<AppUser>()
                .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [DeletedAtUtc] IS NULL", userId)
                .FirstOrDefaultAsync(ct);
            if (user is null)
            {
                await tx.RollbackAsync(ct);
                return OrgCreateOutcome.UserNotFound;
            }

            if (await db.Set<OrgMember>().AnyAsync(m => m.AppUserId == userId && m.LeftAtUtc == null, ct))
            {
                await tx.RollbackAsync(ct);
                return OrgCreateOutcome.AlreadyInOrg;
            }

            var slug = draft.Organization.Slug;
            if (await db.Set<Organization>().AnyAsync(o => o.Slug == slug, ct))
            {
                await tx.RollbackAsync(ct);
                return OrgCreateOutcome.SlugTaken;
            }

            db.Set<Organization>().Add(draft.Organization);
            db.Set<Workspace>().Add(draft.GeneralWorkspace);
            db.Set<OrgMember>().Add(draft.Admin);
            user.PrimaryOrgId ??= draft.Organization.Id; // first-org-wins (EC-040-1)
            await db.SaveChangesAsync(ct);

            var a = draft.Created;
            object[] parameters =
            [
                new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = a.OrganizationId },
                new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = (object?)a.ActorAppUserId ?? DBNull.Value },
                new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = a.Action },
                new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = a.EntityType },
                new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = (object?)a.EntityId ?? DBNull.Value },
                new SqlParameter("@ip", SqlDbType.VarChar, OrgAuditEntry.HashMaxLength) { Value = (object?)a.IpHash ?? DBNull.Value },
                new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = (object?)a.DetailsJson ?? DBNull.Value },
            ];
            await db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);

            await tx.CommitAsync(ct);
            return OrgCreateOutcome.Created;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2627 or 2601 })
        {
            return OrgCreateOutcome.SlugTaken; // UQ_Org_Slug lost a race with a parallel create; the transaction rolls back on dispose
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> TakenSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(slugs);
        var list = slugs.ToList();
        await using var db = await _factory.CreateDbContextAsync(ct);
        var taken = await db.Set<Organization>().AsNoTracking().Where(o => list.Contains(o.Slug)).Select(o => o.Slug).ToListAsync(ct);
        return taken.ToHashSet(StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MyOrgSummary>> ListForMemberAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var primary = await db.Set<AppUser>().AsNoTracking().Where(u => u.Id == userId).Select(u => u.PrimaryOrgId).FirstOrDefaultAsync(ct);
        var rows = await (from m in db.Set<OrgMember>().AsNoTracking()
                          where m.AppUserId == userId && m.LeftAtUtc == null
                          join o in db.Set<Organization>().AsNoTracking() on m.OrganizationId equals o.Id
                          join p in db.Set<Plan>().AsNoTracking() on o.PlanId equals p.Id
                          select new MyOrgSummary(o.Id, o.Slug, o.Name, o.Region, p.Code, m.Role)).ToListAsync(ct);
        return rows.OrderByDescending(r => r.Id == primary).ThenBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.Id).ToList();
    }

    /// <inheritdoc />
    /// <remarks>The Organization row is read under UPDLOCK, ROWLOCK, so two renames of one organization serialise. The audit row uses the database clock (EC-040-6).</remarks>
    public async Task<MyOrgSummary?> RenameAsync(OrganizationRename rename, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rename);
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var org = await db.Set<Organization>()
            .FromSqlRaw("SELECT * FROM [Organization] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", rename.OrgId)
            .FirstOrDefaultAsync(ct);
        if (org is null) return null; // rolled back on dispose
        var role = await db.Set<OrgMember>().AsNoTracking()
            .Where(m => m.OrganizationId == rename.OrgId && m.AppUserId == rename.ActorId && m.LeftAtUtc == null)
            .Select(m => (byte?)m.Role).FirstOrDefaultAsync(ct);
        if (role is null) return null;

        if (!string.Equals(org.Name, rename.Name, StringComparison.Ordinal))
        {
            org.Name = rename.Name;
            await db.SaveChangesAsync(ct);
            object[] parameters =
            [
                new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = rename.OrgId },
                new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = rename.ActorId },
                new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = OrgAuditEntry.OrgUpdatedAction },
                new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = OrgAuditEntry.OrganizationEntityType },
                new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = rename.OrgId },
                new SqlParameter("@ip", SqlDbType.VarChar, OrgAuditEntry.HashMaxLength) { Value = (object?)rename.IpHash ?? DBNull.Value },
                new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = "{\"changed\":[\"name\"]}" },
            ];
            await db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);
        }

        var planCode = await db.Set<Plan>().AsNoTracking().Where(p => p.Id == org.PlanId).Select(p => p.Code).FirstAsync(ct);
        await tx.CommitAsync(ct);
        return new MyOrgSummary(org.Id, org.Slug, org.Name, org.Region, planCode, role.Value);
    }
}
