using MediatR;
using wa.application.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-03 (FR-043-7): archives a workspace; OrgAdmin only. Members return to General, transfers keep their workspace.</summary>
/// <param name="members">Membership port, for the admin check.</param>
/// <param name="workspaces">Workspace persistence port.</param>
/// <param name="telemetry">Hashes the caller address for the audit row.</param>
public sealed class ArchiveWorkspaceHandler(IOrgMemberStore members, IWorkspaceStore workspaces, WaTelemetryReporter telemetry)
    : IRequestHandler<ArchiveWorkspaceCommand, WorkspaceArchiveResult>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IWorkspaceStore _workspaces = workspaces;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not a member, or the workspace is not in the organization.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">The workspace is General.</exception>
    public async Task<WorkspaceArchiveResult> Handle(ArchiveWorkspaceCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);

        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        var result = await _workspaces.ArchiveAsync(request.OrgId, request.WorkspaceId, request.UserId, ipHash, cancellationToken);
        return result.Outcome switch
        {
            WorkspaceArchiveOutcome.NotFound => throw new OrgNotFoundException(),
            WorkspaceArchiveOutcome.General => throw OrganizationValidationException.ForGeneralWorkspaceArchive(),
            _ => result
        };
    }
}
