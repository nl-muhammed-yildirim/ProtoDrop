namespace wa.application.UseCases.Sso;

/// <summary>The Entra settings of one organization, read by slug for the OIDC routes (US-038-01).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="Slug">The organization slug.</param>
/// <param name="TenantId">Normalized tenant id.</param>
/// <param name="ClientId">Normalized client id.</param>
public sealed record OidcLoginConfig(Guid OrgId, string Slug, string TenantId, string ClientId)
{
    /// <summary>Gets the group a member must belong to; null or empty when the whole tenant may sign in (US-038-05).</summary>
    public string? RequiredGroup { get; init; }
}
