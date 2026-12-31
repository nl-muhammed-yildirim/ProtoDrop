namespace wa.application.UseCases.Sso;

/// <summary>Talks to Microsoft Entra ID over OpenID Connect (US-038-01). Implemented in wa.infrastructure.Sso; never throws for IdP failures.</summary>
public interface IEntraOidcClient
{
    /// <summary>Reads <c>authorization_endpoint</c> from the tenant's discovery document.</summary>
    /// <param name="tenantId">Normalized tenant id.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The endpoint, or the reason it could not be read.</returns>
    Task<OidcAuthorizeLookup> GetAuthorizeEndpointAsync(string tenantId, CancellationToken ct);

    /// <summary>Redeems the authorization code (PKCE, no client secret) and validates the id_token: issuer, audience (the org's client id), lifetime, signature and nonce (EC-038-2).</summary>
    /// <param name="tenantId">Normalized tenant id.</param>
    /// <param name="clientId">Normalized client id; the required audience.</param>
    /// <param name="code">Authorization code from the callback.</param>
    /// <param name="redirectUri">The redirect URI used at authorize time.</param>
    /// <param name="codeVerifier">PKCE verifier.</param>
    /// <param name="expectedNonce">Nonce sent at authorize time.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Ok with the identity claims, BadToken or Upstream.</returns>
    Task<OidcRedeemResult> RedeemAsync(string tenantId, string clientId, string code, string redirectUri, string codeVerifier, string expectedNonce, CancellationToken ct);
}
