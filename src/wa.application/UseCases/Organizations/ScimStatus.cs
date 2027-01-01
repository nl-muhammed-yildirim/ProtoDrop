namespace wa.application.UseCases.Organizations;

/// <summary>The SCIM card state of an organization (US-039-03, TA-4.2 #73 <c>scim</c> object).</summary>
/// <param name="Active">True when a current secret exists (provisioning on).</param>
/// <param name="PreviousExpiresAtUtc">UTC instant the previous secret stops working; null when none is live.</param>
/// <param name="BaseUrl">The SCIM base URL the admin pastes into the IdP.</param>
/// <param name="LastSyncAtUtc">UTC instant of the last successful sync, or null.</param>
/// <param name="LastRejectedAtUtc">UTC instant of the last request refused for its secret, or null.</param>
/// <param name="Stale">True when the secret is active and the last sync is older than seven days.</param>
/// <param name="ProvisionedUsers">Count of active SCIM-provisioned users of the organization (US-039-01).</param>
/// <param name="ProvisionedGroups">Count of SCIM groups of the organization (US-039-02).</param>
/// <param name="Groups">The groups by name with their member counts (US-039-02); null reads as none.</param>
public sealed record ScimStatus(bool Active, DateTime? PreviousExpiresAtUtc, string BaseUrl, DateTime? LastSyncAtUtc, DateTime? LastRejectedAtUtc, bool Stale, int ProvisionedUsers = 0, int ProvisionedGroups = 0, IReadOnlyList<ScimGroupSummary>? Groups = null);
