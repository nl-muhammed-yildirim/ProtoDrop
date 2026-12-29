using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-01 (FR-043-1): an org admin creates a workspace on the organization's plan.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The caller.</param>
/// <param name="Name">Workspace name as typed.</param>
/// <param name="Description">Optional description as typed.</param>
/// <param name="ClientIp">Caller address; stored only hashed, on the audit row.</param>
public sealed record CreateWorkspaceCommand(Guid OrgId, Guid UserId, string? Name, string? Description, string? ClientIp) : IRequest<WorkspaceSummary>;
