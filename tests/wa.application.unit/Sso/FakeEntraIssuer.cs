using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace wa.application.unit.Sso;

/// <summary>
/// T-038-01: an in-process stand-in for login.microsoftonline.com. Serves the discovery document, the JWKS (RSA key <c>k1</c>) and the token endpoint
/// for any tenant; the token endpoint enforces PKCE. Shared with the API integration tests through a linked compile item.
/// </summary>
public sealed class FakeEntraIssuer : HttpMessageHandler
{
    private const string Host = "https://login.microsoftonline.com";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RSA _otherRsa = RSA.Create(2048);
    private readonly Dictionary<string, Registration> _codes = [];

    /// <summary>When true the token endpoint answers 503.</summary>
    public bool FailWith5xx { get; set; }

    /// <summary>When true every endpoint answers 400, like Entra for a tenant that does not exist.</summary>
    public bool UnknownTenant { get; set; }

    /// <summary>Time every response waits before it is sent; lets a test trip the client timeout.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Number of requests the fake received.</summary>
    public int RequestCount { get; private set; }

    /// <summary>Computes the S256 PKCE challenge of a verifier.</summary>
    /// <param name="verifier">The code verifier.</param>
    /// <returns>Base64Url(SHA-256(verifier)).</returns>
    public static string ChallengeOf(string verifier) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>Registers an authorization code the token endpoint will redeem.</summary>
    /// <param name="code">The code.</param>
    /// <param name="nonce">Nonce the id_token carries.</param>
    /// <param name="codeChallenge">The PKCE challenge the authorize request carried.</param>
    /// <param name="audience">The <c>aud</c> of the id_token.</param>
    /// <param name="issuer">The <c>iss</c>; null = the tenant's issuer.</param>
    /// <param name="expires">Token expiry; null = one hour from now.</param>
    /// <param name="signWithUnknownKey">Sign with a key that is not in the JWKS.</param>
    /// <param name="subject">The <c>sub</c> claim.</param>
    /// <param name="extraClaims">Further claims (email, given_name, xms_edov, jti, ...); they override the defaults.</param>
    public void RegisterCode(string code, string nonce, string codeChallenge, string audience, string? issuer = null, DateTimeOffset? expires = null, bool signWithUnknownKey = false,
        string subject = "subject-1", IReadOnlyDictionary<string, object>? extraClaims = null) =>
        _codes[code] = new Registration(nonce, codeChallenge, audience, issuer, expires, signWithUnknownKey, subject, extraClaims);

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestCount++;
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
        var uri = request.RequestUri!;
        if (!uri.AbsoluteUri.StartsWith(Host + "/", StringComparison.Ordinal)) return Status(HttpStatusCode.NotFound);
        if (UnknownTenant) return Json(HttpStatusCode.BadRequest, new { error = "invalid_tenant" });
        var segments = uri.AbsolutePath.Trim('/').Split('/');
        var tenant = segments[0];

        if (uri.AbsolutePath.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal))
        {
            return Json(HttpStatusCode.OK, new
            {
                issuer = $"{Host}/{tenant}/v2.0",
                authorization_endpoint = $"{Host}/{tenant}/oauth2/v2.0/authorize",
                token_endpoint = $"{Host}/{tenant}/oauth2/v2.0/token",
                jwks_uri = $"{Host}/{tenant}/discovery/v2.0/keys",
            });
        }

        if (uri.AbsolutePath.EndsWith("/discovery/v2.0/keys", StringComparison.Ordinal))
        {
            var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(_rsa.ExportParameters(false)) { KeyId = "k1" });
            return Json(HttpStatusCode.OK, new { keys = new[] { new { kty = jwk.Kty, use = "sig", alg = "RS256", kid = jwk.Kid, n = jwk.N, e = jwk.E } } });
        }

        if (uri.AbsolutePath.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
        {
            if (FailWith5xx) return Status(HttpStatusCode.ServiceUnavailable);
            var form = (await request.Content!.ReadAsStringAsync(cancellationToken)).Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : string.Empty));
            if (!form.TryGetValue("code", out var code) || !_codes.TryGetValue(code, out var reg)
                || !form.TryGetValue("code_verifier", out var verifier) || ChallengeOf(verifier) != reg.CodeChallenge
                || form.GetValueOrDefault("grant_type") != "authorization_code" || string.IsNullOrEmpty(form.GetValueOrDefault("redirect_uri")))
                return Json(HttpStatusCode.BadRequest, new { error = "invalid_grant" });
            return Json(HttpStatusCode.OK, new { token_type = "Bearer", id_token = Mint(tenant, reg) });
        }

        return Status(HttpStatusCode.NotFound);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _rsa.Dispose();
            _otherRsa.Dispose();
        }

        base.Dispose(disposing);
    }

    private string Mint(string tenant, Registration reg)
    {
        var expires = (reg.Expires ?? DateTimeOffset.UtcNow.AddHours(1)).UtcDateTime;
        var key = new RsaSecurityKey(reg.UnknownKey ? _otherRsa : _rsa) { KeyId = reg.UnknownKey ? "k2" : "k1" };
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = reg.Issuer ?? $"{Host}/{tenant}/v2.0",
            Audience = reg.Audience,
            NotBefore = expires.AddHours(-1),
            IssuedAt = expires.AddHours(-1),
            Expires = expires,
            Claims = Claims(reg),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }

    private static Dictionary<string, object> Claims(Registration reg)
    {
        var claims = new Dictionary<string, object> { ["nonce"] = reg.Nonce, ["sub"] = reg.Subject, ["uti"] = Guid.NewGuid().ToString("n") };
        foreach (var (k, v) in reg.ExtraClaims ?? new Dictionary<string, object>()) claims[k] = v;
        return claims;
    }

    private static HttpResponseMessage Status(HttpStatusCode code) => new(code) { Content = new StringContent(string.Empty) };

    private static HttpResponseMessage Json(HttpStatusCode code, object body) =>
        new(code) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private sealed record Registration(string Nonce, string CodeChallenge, string Audience, string? Issuer, DateTimeOffset? Expires, bool UnknownKey, string Subject, IReadOnlyDictionary<string, object>? ExtraClaims);
}
