using wa.application.UseCases.Sso;

namespace wa.application.UseCases.Organizations;

/// <summary>Persistence port for the identity-provider configuration of an organization (US-038-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface IIdpConfigStore
{
    /// <summary>Lists the configuration rows of the organization.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>One row per provider; empty when none.</returns>
    Task<IReadOnlyList<IdpConfigSummary>> ListAsync(Guid orgId, CancellationToken ct);

    /// <summary>
    /// Inserts or updates the row of (organization, provider) and inserts the <c>sso.config_changed</c> audit row in one transaction. The row is read under a key-range lock,
    /// so two parallel saves cannot both insert. <c>Enforced</c> is false on insert and <c>CreatedAtUtc</c> is kept on update.
    /// </summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="provider">The provider code (<see cref="wa.domain.IdpProvider"/>).</param>
    /// <param name="tenantId">Normalized tenant id.</param>
    /// <param name="clientId">Normalized client id.</param>
    /// <param name="actorId">The acting admin.</param>
    /// <param name="ipHash">HMAC slot of the client IP; null when unknown.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The row as stored.</returns>
    Task<IdpConfigSummary> SaveAsync(Guid orgId, byte provider, string tenantId, string clientId, Guid actorId, string? ipHash, CancellationToken ct);

    /// <summary>Deletes the row of (organization, provider) and inserts the audit row in one transaction (FR-038-5: <c>Enforced</c> goes with the row).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="provider">The provider code.</param>
    /// <param name="actorId">The acting admin.</param>
    /// <param name="ipHash">HMAC slot of the client IP; null when unknown.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>True when a row was deleted; false when there was none.</returns>
    Task<bool> DeleteAsync(Guid orgId, byte provider, Guid actorId, string? ipHash, CancellationToken ct);

    /// <summary>Sets <c>Enforced</c> of the row of (organization, provider) and inserts the <c>sso.config_changed</c> audit row in one transaction (US-038-04).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="provider">The provider code.</param>
    /// <param name="enforced">The new value.</param>
    /// <param name="actorId">The acting admin.</param>
    /// <param name="ipHash">HMAC slot of the client IP; null when unknown.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The row as stored; null when there is none.</returns>
    Task<IdpConfigSummary?> SetEnforcedAsync(Guid orgId, byte provider, bool enforced, Guid actorId, string? ipHash, CancellationToken ct);

    /// <summary>Sets <c>RequiredGroup</c> of the row of (organization, provider) and inserts the <c>sso.config_changed</c> audit row in one transaction (US-038-05).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="provider">The provider code.</param>
    /// <param name="requiredGroup">The normalized group; null clears it.</param>
    /// <param name="actorId">The acting admin.</param>
    /// <param name="ipHash">HMAC slot of the client IP; null when unknown.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The row as stored; null when there is none.</returns>
    Task<IdpConfigSummary?> SetRequiredGroupAsync(Guid orgId, byte provider, string? requiredGroup, Guid actorId, string? ipHash, CancellationToken ct);

    /// <summary>Inserts the <c>sso.login_denied</c> audit row for a member refused by the required-group check (US-038-05). The member's own groups are never stored.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="email">The email of the refused person; null when the token had none.</param>
    /// <param name="requiredGroup">The group that was required.</param>
    /// <param name="reason">One of <c>claim_missing</c>, <c>overage</c>, <c>no_match</c>.</param>
    /// <param name="ipHash">HMAC slot of the client IP; null when unknown.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the row is written.</returns>
    Task WriteSsoLoginDeniedAsync(Guid orgId, string? email, string requiredGroup, string reason, string? ipHash, CancellationToken ct);

    /// <summary>Counts the active members linked to this organization's Entra tenant (<c>AppUser.ExternalId</c> starts with <c>{orgId:n}:</c>).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of linked active members.</returns>
    Task<int> CountLinkedMembersAsync(Guid orgId, CancellationToken ct);

    /// <summary>Counts the active members not yet linked to this organization's Entra tenant.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="excludeAdmins">True to leave OrgAdmins out (they are exempt from enforcement).</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of unlinked active members.</returns>
    Task<int> CountUnlinkedMembersAsync(Guid orgId, bool excludeAdmins, CancellationToken ct);

    /// <summary>Finds the Entra configuration of the organization with the slug.</summary>
    /// <param name="slug">Organization slug.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The configuration; null when the slug is unknown or no Entra row exists.</returns>
    Task<OidcLoginConfig?> FindOidcBySlugAsync(string slug, CancellationToken ct);
}
