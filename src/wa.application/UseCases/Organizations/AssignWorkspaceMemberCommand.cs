using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-03 (FR-043-2): an org admin moves a member into a workspace.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="ActorId">The caller.</param>
/// <param name="WorkspaceId">The target workspace.</param>
/// <param name="TargetId">The member to move.</param>
/// <param name="ClientIp">Caller address; stored only hashed, on the audit row.</param>
public sealed record AssignWorkspaceMemberCommand(Guid OrgId, Guid ActorId, Guid WorkspaceId, Guid TargetId, string? ClientIp) : IRequest<WorkspaceAssignResult>;
