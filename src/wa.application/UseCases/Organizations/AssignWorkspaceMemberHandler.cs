using MediatR;
using wa.application.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-03 (FR-043-2): moves an active member into a workspace; OrgAdmin only. The member's next send uses it.</summary>
/// <param name="members">Membership port, for the admin check.</param>
/// <param name="workspaces">Workspace persistence port.</param>
/// <param name="telemetry">Hashes the caller address for the audit row.</param>
public sealed class AssignWorkspaceMemberHandler(IOrgMemberStore members, IWorkspaceStore workspaces, WaTelemetryReporter telemetry)
    : IRequestHandler<AssignWorkspaceMemberCommand, WorkspaceAssignResult>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IWorkspaceStore _workspaces = workspaces;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not a member, or the workspace or target member is not in the organization.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">The workspace is archived.</exception>
    public async Task<WorkspaceAssignResult> Handle(AssignWorkspaceMemberCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.ActorId, cancellationToken);

        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        var result = await _workspaces.AssignMemberAsync(request.OrgId, request.WorkspaceId, request.TargetId, request.ActorId, ipHash, cancellationToken);
        return result.Outcome switch
        {
            WorkspaceAssignOutcome.WorkspaceNotFound or WorkspaceAssignOutcome.MemberNotFound => throw new OrgNotFoundException(),
            WorkspaceAssignOutcome.WorkspaceArchived => throw OrganizationValidationException.ForWorkspaceArchived(),
            _ => result
        };
    }
}
