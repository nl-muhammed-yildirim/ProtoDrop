namespace wa.application.UseCases.Sso;

/// <summary>The enforced-SSO organization of a user (US-038-04).</summary>
/// <param name="OrgId">The organization that requires SSO.</param>
/// <param name="Slug">Organization slug.</param>
/// <param name="Role">The user's <see cref="wa.domain.OrgMemberRole"/> byte in that organization.</param>
public sealed record SsoEnforcement(Guid OrgId, string Slug, byte Role);

/// <summary>Port: finds the organization that requires SSO for a user (US-038-04, FR-038-5). Implemented in wa.infrastructure.Persistence with a short cache (TA-3.4).</summary>
public interface ISsoEnforcementLookup
{
    /// <summary>Finds the enforcing organization of the user via the primary organization and its Entra configuration.</summary>
    /// <param name="userId">The account.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The enforcement; null when the user has no active primary organization or it does not enforce SSO.</returns>
    Task<SsoEnforcement?> FindAsync(Guid userId, CancellationToken ct);
}
