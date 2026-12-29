using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-01 (FR-043-5): an org admin lists the organization's workspaces.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The caller.</param>
public sealed record ListWorkspacesQuery(Guid OrgId, Guid UserId) : IRequest<IReadOnlyList<WorkspaceSummary>>;
