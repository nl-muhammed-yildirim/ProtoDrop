using MediatR;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Collections;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-02 (FR-043-1): edits a workspace's name, plan and limit overrides; OrgAdmin only.</summary>
/// <param name="members">Membership port, for the admin check.</param>
/// <param name="workspaces">Workspace persistence port.</param>
/// <param name="telemetry">Hashes the caller address for the audit row.</param>
public sealed class UpdateWorkspaceHandler(IOrgMemberStore members, IWorkspaceStore workspaces, WaTelemetryReporter telemetry)
    : IRequestHandler<UpdateWorkspaceCommand, WorkspaceUpdateResult>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IWorkspaceStore _workspaces = workspaces;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not a member, or the workspace is not in the organization.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">The name, plan or limit overrides are invalid, or General would be renamed.</exception>
    /// <exception cref="WorkspaceNameTakenException">Another workspace already has the name.</exception>
    public async Task<WorkspaceUpdateResult> Handle(UpdateWorkspaceCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);

        string? name = null;
        if (request.Name is not null)
        {
            name = CollectionText.NormalizeTitle(request.Name);
            if (name.Length == 0) throw OrganizationValidationException.ForNameRequired();
            if (name.Length > Workspace.NameMaxLength) throw OrganizationValidationException.ForWorkspaceNameTooLong();
        }

        string? plan = null;
        if (request.PlanCode is not null)
        {
            plan = request.PlanCode.Trim();
            if (plan.Length == 0) throw OrganizationValidationException.ForPlanInvalid();
        }

        WorkspaceLimitsOverrides? overrides = null;
        if (request.LimitsOverridesJson is not null)
        {
            if (!WorkspaceLimitsOverrides.TryParse(request.LimitsOverridesJson, out overrides, out var error))
                throw OrganizationValidationException.ForLimitsOverrides(error);
        }

        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        var result = await _workspaces.UpdateAsync(new WorkspaceUpdate(request.OrgId, request.WorkspaceId, request.UserId, name, plan, overrides, ipHash), cancellationToken);
        return result.Outcome switch
        {
            WorkspaceUpdateOutcome.NotFound => throw new OrgNotFoundException(),
            WorkspaceUpdateOutcome.GeneralRename => throw OrganizationValidationException.ForGeneralWorkspaceRename(),
            WorkspaceUpdateOutcome.NameTaken => throw new WorkspaceNameTakenException(result.ExistingName ?? name ?? string.Empty),
            WorkspaceUpdateOutcome.PlanNotFound => throw OrganizationValidationException.ForPlanInvalid(),
            _ => result
        };
    }
}
