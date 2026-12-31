namespace wa.api.Endpoints;

/// <summary>HTTP body of <c>POST /api/v1/orgs/{orgId}/idp/{provider}</c> (TA-4.2 #46).</summary>
/// <param name="TenantId">Entra directory (tenant) id: a GUID or the organization's domain.</param>
/// <param name="ClientId">Entra application (client) id, a GUID.</param>
/// <param name="Enforced">US-038-04: the new "Require SSO" value; sent alone, without an id.</param>
/// <param name="RequiredGroup">US-038-05: the group a member must belong to; empty clears it; sent alone.</param>
internal sealed record SaveIdpConfigRequest(string? TenantId, string? ClientId, bool? Enforced = null, string? RequiredGroup = null);
