using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Removes the identity-provider configuration of an organization (US-038-01, TA-4.2 #46).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
/// <param name="Provider">Provider code from the route; only Entra (0) is accepted.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record DeleteIdpConfigCommand(Guid OrgId, Guid UserId, int Provider, string? ClientIp) : IRequest<Unit>;
