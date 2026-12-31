namespace wa.application.UseCases.Organizations;

/// <summary>The answer of <see cref="GetIdpConfigsQuery"/> (TA-4.2 #73).</summary>
/// <param name="Items">The configured providers.</param>
/// <param name="RedirectUri">The OIDC redirect URI the admin registers in Entra (FR-038-1).</param>
public sealed record IdpConfigList(IReadOnlyList<IdpConfigSummary> Items, string RedirectUri)
{
    /// <summary>Gets the number of active non-admin members who have not signed in with the organization account yet (US-038-04).</summary>
    public int UnlinkedMembers { get; init; }

    /// <summary>Gets the SCIM provisioning state of the organization (US-039-03).</summary>
    public ScimStatus? Scim { get; init; }
}
