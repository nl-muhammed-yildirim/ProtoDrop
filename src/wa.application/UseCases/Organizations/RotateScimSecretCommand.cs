using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Generates the first SCIM secret of an organization, or rotates it (US-039-03, TA-4.2 #49).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record RotateScimSecretCommand(Guid OrgId, Guid UserId, string? ClientIp) : IRequest<RotateScimSecretResult>;
