using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Revokes the SCIM secret of an organization, or only the previous one (US-039-03, TA-4.2 #49).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
/// <param name="PreviousOnly">True to remove only the previous secret ("Revoke old"); false to turn provisioning off.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record RevokeScimSecretCommand(Guid OrgId, Guid UserId, bool PreviousOnly, string? ClientIp) : IRequest<Unit>;
