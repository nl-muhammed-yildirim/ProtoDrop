namespace wa.application.UseCases.Organizations;

/// <summary>One identity-provider configuration as the admin screen shows it (US-038-01). Carries no secret.</summary>
/// <param name="Provider">Provider code (<see cref="wa.domain.IdpProvider"/>).</param>
/// <param name="TenantId">Entra tenant id; null for SAML.</param>
/// <param name="ClientId">Entra client id; null for SAML.</param>
/// <param name="Enforced">True when members must use SSO.</param>
/// <param name="CreatedAtUtc">UTC time of the first connect.</param>
public sealed record IdpConfigSummary(byte Provider, string? TenantId, string? ClientId, bool Enforced, DateTime CreatedAtUtc)
{
    /// <summary>Gets the group a member must belong to for SSO; null when the whole tenant may sign in (US-038-05).</summary>
    public string? RequiredGroup { get; init; }
}
