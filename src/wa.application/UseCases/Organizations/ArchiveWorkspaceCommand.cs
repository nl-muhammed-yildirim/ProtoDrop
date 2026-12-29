using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-03 (FR-043-7): an org admin archives a workspace.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The caller.</param>
/// <param name="WorkspaceId">The workspace to archive.</param>
/// <param name="ClientIp">Caller address; stored only hashed, on the audit row.</param>
public sealed record ArchiveWorkspaceCommand(Guid OrgId, Guid UserId, Guid WorkspaceId, string? ClientIp) : IRequest<WorkspaceArchiveResult>;
