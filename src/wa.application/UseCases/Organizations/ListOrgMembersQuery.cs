using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-02 (TA-4.2 #52): lists the members and open invites of an organization. OrgAdmin only.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The signed-in caller.</param>
public sealed record ListOrgMembersQuery(Guid OrgId, Guid UserId) : IRequest<IReadOnlyList<OrgMemberListItem>>;
