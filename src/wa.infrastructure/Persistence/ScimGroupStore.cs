using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Scim;
using wa.domain;
using wa.domain.Scim;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-039-02 (D-56 to D-59): <see cref="IScimGroupStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// Every query is scoped by the organization id. Every write is one transaction that also writes its <c>scim.group_synced</c> org audit row
/// (actor <c>scim:{slug}</c>, database clock). Lock order (G7): the ScimGroup row first, then the ScimUser rows of the added members, then the member rows.
/// The store never reads or writes <c>AppUser</c>, <c>OrgMember</c>, sessions or SSO links: a group grants nothing (D-58).
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class ScimGroupStore(IDbContextFactory<WaDbContext> factory) : IScimGroupStore
{
    private const string InsertAudit =
        "INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) " +
        "VALUES (@org, NULL, @email, @action, @etype, @eid, NULL, SYSUTCDATETIME(), @details)";

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<ScimGroupResource?> GetAsync(Guid orgId, Guid id, bool withMembers, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var row = await db.Set<ScimGroup>().AsNoTracking().FirstOrDefaultAsync(g => g.OrganizationId == orgId && g.Id == id, ct);
        if (row is null) return null;
        var members = withMembers ? await MembersOfAsync(db, [row.Id], ct) : null;
        return ToResource(row, members?.GetValueOrDefault(row.Id) ?? (withMembers ? [] : null));
    }

    /// <inheritdoc />
    public async Task<ScimGroupPage> ListAsync(Guid orgId, ScimGroupFilter? filter, int startIndex, int count, bool withMembers, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var query = db.Set<ScimGroup>().AsNoTracking().Where(g => g.OrganizationId == orgId);
        if (filter is not null)
        {
            var value = filter.Value;
            query = filter.ByExternalId ? query.Where(g => g.ExternalId == value) : query.Where(g => g.Name == value);
        }

        var total = await query.CountAsync(ct);
        var rows = count == 0
            ? []
            : await query.OrderBy(g => g.CreatedAtUtc).ThenBy(g => g.Id).Skip(startIndex - 1).Take(count).ToListAsync(ct);
        var members = withMembers && rows.Count > 0 ? await MembersOfAsync(db, rows.Select(r => r.Id).ToList(), ct) : null;
        return new ScimGroupPage(total, startIndex, rows.Select(r => ToResource(r, withMembers ? members?.GetValueOrDefault(r.Id) ?? [] : null)).ToList());
    }

    /// <inheritdoc />
    public async Task<ScimGroupWriteResult?> UpsertAsync(ScimGroupUpsert request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return request.Id is null ? await CreateCoreAsync(request, ct) : await PatchCoreAsync(request, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            throw ScimRequestException.GroupConflict();
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid orgId, string orgSlug, Guid id, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var group = await LockGroupAsync(db, orgId, id, ct);
        if (group is null) return false;

        // The database cascade removes the member rows.
        db.Set<ScimGroup>().Remove(group);
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, orgSlug, id, ScimProtocol.ActionDeleted, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<ScimGroupWriteResult?> CreateCoreAsync(ScimGroupUpsert request, CancellationToken ct)
    {
        var w = request.Create ?? throw ScimRequestException.InvalidValue("The request holds no group.");
        var name = w.DisplayName.Trim();
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (await db.Set<ScimGroup>().AnyAsync(g => g.OrganizationId == request.OrgId && g.Name == name, ct)) throw ScimRequestException.GroupConflict();

        var group = new ScimGroup
        {
            Id = Guid.NewGuid(),
            OrganizationId = request.OrgId,
            Name = name,
            ExternalId = w.ExternalId,
            CreatedAtUtc = request.NowUtc,
            UpdatedAtUtc = request.NowUtc,
        };
        db.Set<ScimGroup>().Add(group);
        await db.SaveChangesAsync(ct);

        await LockUsersAsync(db, request.OrgId, w.Members, ct);
        foreach (var m in w.Members) db.Set<ScimGroupMember>().Add(new ScimGroupMember { ScimGroupId = group.Id, ScimUserId = m });
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, request.OrgId, request.OrgSlug, group.Id, ScimProtocol.ActionCreated, ct);
        await tx.CommitAsync(ct);
        return new ScimGroupWriteResult(ToResource(group, w.Members.ToList()), MembersChanged: w.Members.Count > 0, Created: true);
    }

    private async Task<ScimGroupWriteResult?> PatchCoreAsync(ScimGroupUpsert request, CancellationToken ct)
    {
        var id = request.Id!.Value;
        var ops = request.Patch ?? throw ScimRequestException.InvalidValue("The request holds no change.");
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var group = await LockGroupAsync(db, request.OrgId, id, ct);
        if (group is null) return null;

        var memberRows = await db.Set<ScimGroupMember>().Where(m => m.ScimGroupId == id).ToListAsync(ct);
        var stored = memberRows.Select(m => m.ScimUserId).ToList();
        var next = ScimGroupPatchApplier.Apply(new ScimGroupWrite(group.Name, group.ExternalId, stored), ops);

        var name = next.DisplayName.Trim();
        var oldSet = stored.ToHashSet();
        var newSet = next.Members.ToHashSet();
        var membersChanged = !oldSet.SetEquals(newSet);
        var attributesChanged = !string.Equals(name, group.Name, StringComparison.Ordinal) || !string.Equals(next.ExternalId, group.ExternalId, StringComparison.Ordinal);
        if (!membersChanged && !attributesChanged) return new ScimGroupWriteResult(ToResource(group, stored), MembersChanged: false, Created: false);

        var added = newSet.Where(u => !oldSet.Contains(u)).ToList();
        if (added.Count > 0) await LockUsersAsync(db, request.OrgId, added, ct);

        // A concurrent user delete cascades the member row away; a set-based delete is then a no-op (G6), where a tracked Remove would throw.
        var removed = memberRows.Where(m => !newSet.Contains(m.ScimUserId)).Select(m => m.ScimUserId).ToList();
        if (removed.Count > 0)
        {
            var json = JsonSerializer.Serialize(removed.Select(i => i.ToString("D")));
            await db.Database.ExecuteSqlRawAsync(
                "DELETE FROM [ScimGroupMember] WHERE [ScimGroupId] = {0} AND [ScimUserId] IN (SELECT CONVERT(uniqueidentifier, [value]) FROM OPENJSON({1}))", [id, json], ct);
        }
        foreach (var userId in added) db.Set<ScimGroupMember>().Add(new ScimGroupMember { ScimGroupId = id, ScimUserId = userId });
        group.Name = name;
        group.ExternalId = next.ExternalId;
        group.UpdatedAtUtc = request.NowUtc;
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, request.OrgId, request.OrgSlug, id, ScimProtocol.ActionUpdated, ct);
        await tx.CommitAsync(ct);
        return new ScimGroupWriteResult(ToResource(group, next.Members.ToList()), membersChanged, Created: false);
    }

    // G7 step 1: the group row, scoped by the organization, under an update lock.
    private static Task<ScimGroup?> LockGroupAsync(WaDbContext db, Guid orgId, Guid id, CancellationToken ct) =>
        db.Set<ScimGroup>()
            .FromSqlRaw("SELECT * FROM [ScimGroup] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [OrganizationId] = {1}", id, orgId)
            .FirstOrDefaultAsync(ct);

    // G7 step 2: read-lock the user rows that join; every id must be a ScimUser of this organization. One message for an absent id and a foreign one.
    private static async Task LockUsersAsync(WaDbContext db, Guid orgId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        var json = JsonSerializer.Serialize(ids.Select(i => i.ToString("D")));
        var found = await db.Set<ScimUser>()
            .FromSqlRaw(
                "SELECT * FROM [ScimUser] WITH (REPEATABLEREAD, ROWLOCK) WHERE [OrganizationId] = {0} AND [Id] IN (SELECT CONVERT(uniqueidentifier, [value]) FROM OPENJSON({1}))",
                orgId, json)
            .AsNoTracking()
            .ToListAsync(ct);
        if (found.Count != ids.Count) throw ScimRequestException.UnknownMember();
    }

    private static async Task<Dictionary<Guid, List<Guid>>> MembersOfAsync(WaDbContext db, IReadOnlyCollection<Guid> groupIds, CancellationToken ct)
    {
        var rows = await db.Set<ScimGroupMember>().AsNoTracking()
            .Where(m => groupIds.Contains(m.ScimGroupId))
            .OrderBy(m => m.ScimUserId)
            .ToListAsync(ct);
        return rows.GroupBy(m => m.ScimGroupId).ToDictionary(g => g.Key, g => g.Select(m => m.ScimUserId).ToList());
    }

    private static ScimGroupResource ToResource(ScimGroup g, IReadOnlyList<Guid>? members) =>
        new(g.Id, g.Name, g.ExternalId, g.CreatedAtUtc, g.UpdatedAtUtc, members);

    private static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException is SqlException { Number: 2627 or 2601 };

    private static Task<int> WriteAuditAsync(WaDbContext db, Guid orgId, string orgSlug, Guid groupId, string action, CancellationToken ct)
    {
        object[] parameters =
        [
            new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = orgId },
            new SqlParameter("@email", SqlDbType.VarChar, OrgAuditEntry.ActorEmailMaxLength) { Value = "scim:" + orgSlug },
            new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = OrgAuditEntry.ScimGroupSyncedAction },
            new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = OrgAuditEntry.ScimGroupEntityType },
            new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = groupId },
            new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = JsonSerializer.Serialize(new { action }) },
        ];
        return db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);
    }
}
