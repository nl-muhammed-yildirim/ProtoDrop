using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-043-01: <see cref="IWorkspaceStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// The org audit rows are insert-only: this store never updates or deletes them.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class WorkspaceStore(IDbContextFactory<WaDbContext> factory) : IWorkspaceStore
{
    private const string InsertAudit =
        "INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) " +
        "VALUES (@org, @actor, NULL, @action, @etype, @eid, @ip, SYSUTCDATETIME(), @details)";

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        try
        {
            await using var db = await _factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await ExistingNameAsync(db, draft, ct) is { } taken) return new WorkspaceCreateResult(null, taken);

            var plan = await (from o in db.Set<Organization>().AsNoTracking()
                              where o.Id == draft.OrgId
                              join p in db.Set<Plan>().AsNoTracking() on o.PlanId equals p.Id
                              select new { p.Id, p.Code }).FirstAsync(ct);
            db.Set<Workspace>().Add(new Workspace
            {
                Id = draft.Id,
                OrganizationId = draft.OrgId,
                Name = draft.Name,
                Description = draft.Description,
                PlanId = plan.Id,
                Status = Workspace.ActiveStatus,
                CreatedAtUtc = draft.CreatedAtUtc
            });
            await db.SaveChangesAsync(ct);

            object[] parameters =
            [
                new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = draft.OrgId },
                new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = draft.ActorId },
                new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = OrgAuditEntry.WorkspaceCreatedAction },
                new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = OrgAuditEntry.WorkspaceEntityType },
                new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = draft.Id },
                new SqlParameter("@ip", SqlDbType.VarChar, OrgAuditEntry.HashMaxLength) { Value = (object?)draft.IpHash ?? DBNull.Value },
                new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = JsonSerializer.Serialize(new { name = draft.Name, plan = plan.Code }) },
            ];
            await db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);

            await tx.CommitAsync(ct);
            return new WorkspaceCreateResult(plan.Code, null);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2627 or 2601 })
        {
            // UQ_Workspace_Org_Name lost a race; the transaction was rolled back on dispose. Read the winner on a fresh context.
            await using var db = await _factory.CreateDbContextAsync(ct);
            return new WorkspaceCreateResult(null, await ExistingNameAsync(db, draft, ct) ?? draft.Name);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await (from w in db.Set<Workspace>().AsNoTracking()
                      where w.OrganizationId == orgId
                      join p in db.Set<Plan>().AsNoTracking() on w.PlanId equals p.Id
                      orderby w.Name
                      select new WorkspaceRow(w.Id, w.Name, w.Description, p.Code, w.Status, w.CreatedAtUtc, w.LimitsOverrides)).ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, WorkspaceSentTotals>> SumSentByWorkspaceAsync(Guid orgId, DateTime sinceUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // IX_Transfer_WS (WorkspaceId, Status, CreatedAtUtc DESC) serves the join + status + window predicates.
        var rows = await (from t in db.Set<Transfer>().AsNoTracking()
                          join w in db.Set<Workspace>().AsNoTracking() on t.WorkspaceId equals w.Id
                          where w.OrganizationId == orgId && t.CreatedAtUtc >= sinceUtc
                              && (t.Status == TransferStatus.Active || t.Status == TransferStatus.Expired
                                  || t.Status == TransferStatus.DownloadLimit || t.Status == TransferStatus.Deleted)
                          group t by t.WorkspaceId into g
                          select new { WorkspaceId = g.Key, Bytes = g.Sum(x => x.TotalBytes), Count = g.Count() }).ToListAsync(ct);
        return rows.Where(r => r.WorkspaceId != null)
            .ToDictionary(r => r.WorkspaceId!.Value, r => new WorkspaceSentTotals(r.Bytes, r.Count));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var generalId = await db.Set<Workspace>().AsNoTracking()
            .Where(w => w.OrganizationId == orgId && w.Name == Workspace.GeneralName)
            .Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        var activeIds = await db.Set<Workspace>().AsNoTracking()
            .Where(w => w.OrganizationId == orgId && w.Status == Workspace.ActiveStatus)
            .Select(w => w.Id).ToListAsync(ct);
        var assigned = await db.Set<OrgMember>().AsNoTracking()
            .Where(m => m.OrganizationId == orgId && m.LeftAtUtc == null)
            .GroupBy(m => m.WorkspaceId)
            .Select(g => new { WorkspaceId = g.Key, Count = g.Count() }).ToListAsync(ct);

        var active = activeIds.ToHashSet();
        var counts = new Dictionary<Guid, int>();
        foreach (var group in assigned)
        {
            // Unassigned, archived or dangling members count in General.
            var key = group.WorkspaceId is { } w && active.Contains(w) ? w : generalId;
            if (key is { } k) counts[k] = counts.GetValueOrDefault(k) + group.Count;
        }

        return counts;
    }

    /// <inheritdoc />
    public async Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // UPDLOCK before the member read serializes with AssignMemberAsync: no assign can commit between the re-home read and the status update.
        var workspace = await db.Set<Workspace>()
            .FromSqlRaw("SELECT * FROM [Workspace] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [OrganizationId] = {1}", workspaceId, orgId)
            .FirstOrDefaultAsync(ct);
        if (workspace is null) return new WorkspaceArchiveResult(WorkspaceArchiveOutcome.NotFound, 0);
        if (string.Equals(workspace.Name, Workspace.GeneralName, StringComparison.Ordinal)) return new WorkspaceArchiveResult(WorkspaceArchiveOutcome.General, 0);
        if (workspace.Status == Workspace.ArchivedStatus) return new WorkspaceArchiveResult(WorkspaceArchiveOutcome.AlreadyArchived, 0);

        workspace.Status = Workspace.ArchivedStatus;
        var members = await db.Set<OrgMember>().Where(m => m.OrganizationId == orgId && m.WorkspaceId == workspaceId).ToListAsync(ct);
        foreach (var member in members) member.WorkspaceId = null; // back to General
        await db.SaveChangesAsync(ct);

        await InsertAuditAsync(db, orgId, actorId, OrgAuditEntry.WorkspaceArchivedAction, OrgAuditEntry.WorkspaceEntityType, workspaceId, ipHash,
            JsonSerializer.Serialize(new { name = workspace.Name, reHomedMembers = members.Count }), ct);
        await tx.CommitAsync(ct);
        return new WorkspaceArchiveResult(WorkspaceArchiveOutcome.Archived, members.Count);
    }

    /// <inheritdoc />
    public async Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // UPDLOCK holds the workspace row until commit, so a concurrent archive cannot slip in between the active check and the member update.
        var workspace = await db.Set<Workspace>()
            .FromSqlRaw("SELECT * FROM [Workspace] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [OrganizationId] = {1}", workspaceId, orgId)
            .AsNoTracking().FirstOrDefaultAsync(ct);
        if (workspace is null) return new WorkspaceAssignResult(WorkspaceAssignOutcome.WorkspaceNotFound, null);
        var member = await db.Set<OrgMember>().FirstOrDefaultAsync(m => m.OrganizationId == orgId && m.AppUserId == targetUserId && m.LeftAtUtc == null, ct);
        if (member is null) return new WorkspaceAssignResult(WorkspaceAssignOutcome.MemberNotFound, workspace.Name);
        if (workspace.Status != Workspace.ActiveStatus) return new WorkspaceAssignResult(WorkspaceAssignOutcome.WorkspaceArchived, workspace.Name);

        // General is stored as null (FR-043-2), so it stays the fallback and never holds explicit ids.
        Guid? target = string.Equals(workspace.Name, Workspace.GeneralName, StringComparison.Ordinal) ? null : workspaceId;
        var before = member.WorkspaceId;
        if (before == target) return new WorkspaceAssignResult(WorkspaceAssignOutcome.Unchanged, workspace.Name);

        member.WorkspaceId = target;
        await db.SaveChangesAsync(ct);
        await InsertAuditAsync(db, orgId, actorId, OrgAuditEntry.WorkspaceMemberChangedAction, OrgAuditEntry.MemberEntityType, targetUserId, ipHash,
            JsonSerializer.Serialize(new { from = before?.ToString("n"), to = target?.ToString("n") }), ct);
        await tx.CommitAsync(ct);
        return new WorkspaceAssignResult(WorkspaceAssignOutcome.Assigned, workspace.Name);
    }

    /// <inheritdoc />
    public async Task<WorkspaceUpdateResult> UpdateAsync(WorkspaceUpdate update, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(update);
        try
        {
            await using var db = await _factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // UPDLOCK serializes with archive/assign on the same workspace row.
            var workspace = await db.Set<Workspace>()
                .FromSqlRaw("SELECT * FROM [Workspace] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [OrganizationId] = {1}", update.WorkspaceId, update.OrgId)
                .FirstOrDefaultAsync(ct);
            if (workspace is null) return new WorkspaceUpdateResult(WorkspaceUpdateOutcome.NotFound);

            var nameChanged = update.Name is not null && !string.Equals(update.Name, workspace.Name, StringComparison.Ordinal);
            if (nameChanged)
            {
                if (string.Equals(workspace.Name, Workspace.GeneralName, StringComparison.Ordinal))
                    return new WorkspaceUpdateResult(WorkspaceUpdateOutcome.GeneralRename);
                // Database collation, the same rule as UQ_Workspace_Org_Name.
                var taken = await db.Set<Workspace>().AsNoTracking()
                    .Where(w => w.OrganizationId == update.OrgId && w.Id != update.WorkspaceId && w.Name == update.Name)
                    .Select(w => (string?)w.Name).FirstOrDefaultAsync(ct);
                if (taken is not null) return new WorkspaceUpdateResult(WorkspaceUpdateOutcome.NameTaken, ExistingName: taken);
            }

            var currentPlanCode = await db.Set<Plan>().AsNoTracking().Where(p => p.Id == workspace.PlanId).Select(p => p.Code).FirstAsync(ct);
            var planCode = currentPlanCode;
            var planId = workspace.PlanId;
            var planChanged = false;
            if (update.PlanCode is not null)
            {
                var target = await db.Set<Plan>().AsNoTracking().Where(p => p.Code == update.PlanCode).Select(p => new { p.Id, p.Code }).FirstOrDefaultAsync(ct);
                if (target is null) return new WorkspaceUpdateResult(WorkspaceUpdateOutcome.PlanNotFound);
                planChanged = target.Id != workspace.PlanId;
                planId = target.Id;
                planCode = target.Code;
            }

            var before = WorkspaceLimitsOverrides.TryParse(workspace.LimitsOverrides, out var old, out _) ? old : WorkspaceLimitsOverrides.None;
            var beforeValues = before.ToValues();
            var after = update.LimitsOverrides ?? before;
            var afterValues = after.ToValues();
            var diff = new Dictionary<string, object>();
            foreach (var key in WorkspaceLimitsOverrides.Keys)
            {
                var hadBefore = beforeValues.TryGetValue(key, out var from);
                var hasAfter = afterValues.TryGetValue(key, out var to);
                if (hadBefore == hasAfter && from == to) continue;
                diff[key] = new { from = hadBefore ? (long?)from : null, to = hasAfter ? (long?)to : null };
            }

            var limitsChanged = diff.Count > 0;
            if (!nameChanged && !planChanged && !limitsChanged)
                return new WorkspaceUpdateResult(WorkspaceUpdateOutcome.Unchanged, workspace.Name, planCode, workspace.Status, afterValues);

            var changed = new List<string>();
            if (nameChanged)
            {
                workspace.Name = update.Name!;
                changed.Add("name");
            }

            if (planChanged)
            {
                workspace.PlanId = planId;
                changed.Add("plan");
            }

            if (limitsChanged)
            {
                workspace.LimitsOverrides = after.ToJson();
                changed.Add("limits");
            }

            await db.SaveChangesAsync(ct);

            // Limits-only diff: a rename is recorded as "name" in changed, without the old or new text.
            var details = new Dictionary<string, object> { ["changed"] = changed };
            if (planChanged) details["plan"] = new { from = currentPlanCode, to = planCode };
            if (limitsChanged) details["limits"] = diff;
            await InsertAuditAsync(db, update.OrgId, update.ActorId, OrgAuditEntry.WorkspaceUpdatedAction, OrgAuditEntry.WorkspaceEntityType, update.WorkspaceId, update.IpHash,
                JsonSerializer.Serialize(details), ct);
            await tx.CommitAsync(ct);
            return new WorkspaceUpdateResult(WorkspaceUpdateOutcome.Updated, workspace.Name, planCode, workspace.Status, afterValues);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2627 or 2601 })
        {
            // UQ_Workspace_Org_Name lost a race; the transaction was rolled back on dispose.
            return new WorkspaceUpdateResult(WorkspaceUpdateOutcome.NameTaken, ExistingName: update.Name);
        }
    }

    private static Task<int> InsertAuditAsync(WaDbContext db, Guid orgId, Guid actorId, string action, string entityType, Guid entityId, string? ipHash, string details, CancellationToken ct)
    {
        object[] parameters =
        [
            new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = orgId },
            new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = actorId },
            new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = action },
            new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = entityType },
            new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = entityId },
            new SqlParameter("@ip", SqlDbType.VarChar, OrgAuditEntry.HashMaxLength) { Value = (object?)ipHash ?? DBNull.Value },
            new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = details },
        ];
        return db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);
    }

    // Compares with the database collation, the same rule as UQ_Workspace_Org_Name.
    private static Task<string?> ExistingNameAsync(WaDbContext db, WorkspaceDraft draft, CancellationToken ct) =>
        db.Set<Workspace>().AsNoTracking().Where(w => w.OrganizationId == draft.OrgId && w.Name == draft.Name)
            .Select(w => (string?)w.Name).FirstOrDefaultAsync(ct);
}
