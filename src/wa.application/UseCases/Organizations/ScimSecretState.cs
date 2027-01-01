namespace wa.application.UseCases.Organizations;

/// <summary>Stored SCIM state of one organization (US-039-03). Holds hashes only; they never leave the application layer.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="Slug">The organization slug.</param>
/// <param name="CurrentHash">SHA-256 of the current secret, or null when provisioning is off.</param>
/// <param name="PreviousHash">SHA-256 of the previous secret during the grace period, or null.</param>
/// <param name="PreviousExpiresAtUtc">UTC instant the previous secret stops working, or null.</param>
/// <param name="LastSyncAtUtc">UTC instant of the last successful sync, or null.</param>
/// <param name="LastRejectedAtUtc">UTC instant of the last request refused for its secret, or null.</param>
/// <param name="ProvisionedUsers">Count of active SCIM-provisioned users of the organization (US-039-01); filled by <c>GetAsync</c> only.</param>
/// <param name="ProvisionedGroups">Count of SCIM groups of the organization (US-039-02); filled by <c>GetAsync</c> only.</param>
/// <param name="Groups">The groups by name, capped at the protocol maximum (US-039-02); filled by <c>GetAsync</c> only.</param>
public sealed record ScimSecretState(
    Guid OrgId,
    string Slug,
    byte[]? CurrentHash,
    byte[]? PreviousHash,
    DateTime? PreviousExpiresAtUtc,
    DateTime? LastSyncAtUtc,
    DateTime? LastRejectedAtUtc,
    int ProvisionedUsers = 0,
    int ProvisionedGroups = 0,
    IReadOnlyList<ScimGroupSummary>? Groups = null);
