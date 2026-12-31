namespace wa.api.Endpoints;

/// <summary>HTTP body of <c>POST /api/v1/orgs/{orgId}/idp/{provider}</c> (TA-4.2 #46).</summary>
/// <param name="TenantId">Entra directory (tenant) id: a GUID or the organization's domain.</param>
/// <param name="ClientId">Entra application (client) id, a GUID.</param>
internal sealed record SaveIdpConfigRequest(string? TenantId, string? ClientId);
