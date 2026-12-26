using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Changes a member's role (US-040-02, endpoint 54).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="ActorId">The session user; must be an active OrgAdmin.</param>
/// <param name="TargetId">The member whose role changes.</param>
/// <param name="Role">Wire name from the request body: <c>member</c> or <c>orgAdmin</c>.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record UpdateOrgMemberCommand(Guid OrgId, Guid ActorId, Guid TargetId, string? Role, string? ClientIp) : IRequest<UpdateOrgMemberResult>;

/// <summary>Result of a role change.</summary>
/// <param name="UserId">The member.</param>
/// <param name="Role">Wire name of the role now held.</param>
public sealed record UpdateOrgMemberResult(Guid UserId, string Role);
