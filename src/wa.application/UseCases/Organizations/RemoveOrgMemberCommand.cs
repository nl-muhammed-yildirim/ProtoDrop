using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Removes a member from an organization (US-040-02, endpoint 55).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="ActorId">The session user; must be an active OrgAdmin.</param>
/// <param name="TargetId">The member to remove.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record RemoveOrgMemberCommand(Guid OrgId, Guid ActorId, Guid TargetId, string? ClientIp) : IRequest<RemoveOrgMemberResult>;

/// <summary>Result of a removal.</summary>
/// <param name="UserId">The removed member.</param>
/// <param name="ReHomedTransfers">Transfers made anonymous.</param>
public sealed record RemoveOrgMemberResult(Guid UserId, int ReHomedTransfers);
