namespace wa.application.UseCases.Organizations;

/// <summary>The answer of <see cref="GetIdpConfigsQuery"/> (TA-4.2 #73).</summary>
/// <param name="Items">The configured providers.</param>
/// <param name="RedirectUri">The OIDC redirect URI the admin registers in Entra (FR-038-1).</param>
public sealed record IdpConfigList(IReadOnlyList<IdpConfigSummary> Items, string RedirectUri);
