using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-02 (FR-043-1): an org admin edits a workspace's name, plan or limit overrides. A null field is left unchanged.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The caller.</param>
/// <param name="WorkspaceId">The workspace to edit.</param>
/// <param name="Name">New name, or null.</param>
/// <param name="PlanCode">New plan code, or null.</param>
/// <param name="LimitsOverridesJson">The full new override set as JSON (<c>{}</c> clears), or null.</param>
/// <param name="ClientIp">Caller address; stored only hashed, on the audit row.</param>
public sealed record UpdateWorkspaceCommand(Guid OrgId, Guid UserId, Guid WorkspaceId, string? Name, string? PlanCode, string? LimitsOverridesJson, string? ClientIp)
    : IRequest<WorkspaceUpdateResult>;
