using Microsoft.EntityFrameworkCore;
using wa.application.Limits;
using wa.application.Ports;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>EF adapter for IWorkspacePlanStore (US-040-04): AppUser → OrgMember → assigned or General Workspace, and Workspace/Org plan codes plus the workspace LimitsOverrides (US-043-02), over a fresh WaDbContext per call.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class WorkspacePlanStore(IDbContextFactory<WaDbContext> factory) : IWorkspacePlanStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<SendingWorkspace?> GetSendingWorkspaceAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        var query =
            from u in db.Set<AppUser>().AsNoTracking()
            where u.Id == userId && u.DeletedAtUtc == null && u.PrimaryOrgId != null
            join m in db.Set<OrgMember>().AsNoTracking()
                on new { OrgId = u.PrimaryOrgId!.Value, UserId = u.Id } equals new { OrgId = m.OrganizationId, UserId = m.AppUserId }
            where m.LeftAtUtc == null
            join w in db.Set<Workspace>().AsNoTracking() on m.OrganizationId equals w.OrganizationId
            where w.Status == Workspace.ActiveStatus && (w.Id == m.WorkspaceId || w.Name == Workspace.GeneralName)
            orderby (w.Id == m.WorkspaceId ? 0 : 1) // US-043-03: the assigned active workspace first, else General
            select new SendingWorkspace(w.Id, w.Name, m.OrganizationId);
        return await query.FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<WorkspacePlanCodes?> GetPlanCodesAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        var query =
            from w in db.Set<Workspace>().AsNoTracking()
            where w.Id == workspaceId
            join wp in db.Set<Plan>().AsNoTracking() on w.PlanId equals wp.Id
            join o in db.Set<Organization>().AsNoTracking() on w.OrganizationId equals o.Id
            join op in db.Set<Plan>().AsNoTracking() on o.PlanId equals op.Id
            select new WorkspacePlanCodes(wp.Code, op.Code, w.Status == Workspace.ActiveStatus, w.LimitsOverrides);
        return await query.FirstOrDefaultAsync(cancellationToken);
    }
}
