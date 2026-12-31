using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Connects or updates the Entra ID configuration of an organization (US-038-01, TA-4.2 #46).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
/// <param name="Provider">Provider code from the route; only Entra (0) is accepted.</param>
/// <param name="TenantId">Tenant id as typed.</param>
/// <param name="ClientId">Client id as typed.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record SaveIdpConfigCommand(Guid OrgId, Guid UserId, int Provider, string? TenantId, string? ClientId, string? ClientIp) : IRequest<IdpConfigSummary>
{
    /// <summary>Gets the new "Require SSO" value (US-038-04); set alone, without a tenant or client id.</summary>
    public bool? Enforced { get; init; }

    /// <summary>Gets the new required group (US-038-05); null means not sent, empty means clear. Set alone, without a tenant id, client id or Enforced.</summary>
    public string? RequiredGroup { get; init; }
}
