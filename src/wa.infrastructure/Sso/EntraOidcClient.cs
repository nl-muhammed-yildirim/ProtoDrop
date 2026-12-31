using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using wa.application.UseCases.Sso;

namespace wa.infrastructure.Sso;

/// <summary>
/// US-038-01 (FR-038-1, EC-038-2, D8): Microsoft Entra ID over OpenID Connect with a plain <see cref="HttpClient"/>. The Entra authority is a protocol constant.
/// Reads the discovery document and the JWKS on every call (no cache). Public client + PKCE: no client secret. Logs only the upstream status code, never a code, token or tenant.
/// </summary>
public sealed partial class EntraOidcClient : IEntraOidcClient
{
    private const string Authority = "https://login.microsoftonline.com/";

    private readonly HttpClient _http;
    private readonly ILogger<EntraOidcClient> _logger;

    /// <summary>Initializes a new instance of the <see cref="EntraOidcClient"/> class.</summary>
    /// <param name="http">HTTP client with the 10 s timeout (TA-4.1.7).</param>
    /// <param name="logger">Logger for upstream status codes; defaults to a no-op logger.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="http"/> is null.</exception>
    public EntraOidcClient(HttpClient http, ILogger<EntraOidcClient>? logger = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _logger = logger ?? NullLogger<EntraOidcClient>.Instance;
    }

    /// <inheritdoc />
    public async Task<OidcAuthorizeLookup> GetAuthorizeEndpointAsync(string tenantId, CancellationToken ct)
    {
        var (outcome, config) = await DiscoverAsync(tenantId, ct);
        if (outcome != SsoTestOutcome.Ok || config is null) return new OidcAuthorizeLookup(outcome, null);
        return IsHttps(config.AuthorizationEndpoint)
            ? new OidcAuthorizeLookup(SsoTestOutcome.Ok, config.AuthorizationEndpoint)
            : new OidcAuthorizeLookup(SsoTestOutcome.BadToken, null);
    }

    /// <inheritdoc />
    public async Task<SsoTestOutcome> RedeemAsync(string tenantId, string clientId, string code, string redirectUri, string codeVerifier, string expectedNonce, CancellationToken ct)
    {
        try
        {
            var (outcome, config) = await DiscoverAsync(tenantId, ct);
            if (outcome != SsoTestOutcome.Ok || config is null) return outcome;
            if (!IsHttps(config.TokenEndpoint) || !IsHttps(config.JwksUri) || string.IsNullOrEmpty(config.Issuer)) return SsoTestOutcome.BadToken;

            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = clientId,
                ["code"] = code,
                ["redirect_uri"] = redirectUri,
                ["code_verifier"] = codeVerifier,
            };
            using var tokenResponse = await _http.PostAsync(new Uri(config.TokenEndpoint), new FormUrlEncodedContent(form), ct);
            var tokenOutcome = Classify(tokenResponse, "token");
            if (tokenOutcome != SsoTestOutcome.Ok) return tokenOutcome;
            string? idToken;
            using (var doc = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(ct)))
                idToken = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("id_token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (string.IsNullOrEmpty(idToken)) return SsoTestOutcome.BadToken;

            using var jwksResponse = await _http.GetAsync(new Uri(config.JwksUri), ct);
            var jwksOutcome = Classify(jwksResponse, "jwks");
            if (jwksOutcome != SsoTestOutcome.Ok) return jwksOutcome;
            var keys = new JsonWebKeySet(await jwksResponse.Content.ReadAsStringAsync(ct)).GetSigningKeys();

            var parameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = config.Issuer,
                ValidateAudience = true,
                ValidAudience = clientId,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                IssuerSigningKeys = keys,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            };
            var result = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, parameters);
            if (!result.IsValid) return SsoTestOutcome.BadToken;
            return result.Claims.TryGetValue("nonce", out var nonce) && nonce is string n && string.Equals(n, expectedNonce, StringComparison.Ordinal)
                ? SsoTestOutcome.Ok
                : SsoTestOutcome.BadToken;
        }
        catch (HttpRequestException) { return SsoTestOutcome.Upstream; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return SsoTestOutcome.Upstream; } // HttpClient timeout
        catch (JsonException) { return SsoTestOutcome.BadToken; }
        catch (ArgumentException) { return SsoTestOutcome.BadToken; } // malformed JWKS or discovery content
    }

    private async Task<(SsoTestOutcome Outcome, OpenIdConnectConfiguration? Config)> DiscoverAsync(string tenantId, CancellationToken ct)
    {
        var url = new Uri($"{Authority}{Uri.EscapeDataString(tenantId)}/v2.0/.well-known/openid-configuration");
        try
        {
            using var response = await _http.GetAsync(url, ct);
            var outcome = Classify(response, "discovery");
            if (outcome != SsoTestOutcome.Ok) return (outcome, null);
            return (SsoTestOutcome.Ok, new OpenIdConnectConfiguration(await response.Content.ReadAsStringAsync(ct)));
        }
        catch (HttpRequestException) { return (SsoTestOutcome.Upstream, null); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (SsoTestOutcome.Upstream, null); } // HttpClient timeout
        catch (Exception ex) when (ex is JsonException or ArgumentException) { return (SsoTestOutcome.BadToken, null); }
    }

    private SsoTestOutcome Classify(HttpResponseMessage response, string operation)
    {
        var status = (int)response.StatusCode;
        if (status is >= 200 and < 300) return SsoTestOutcome.Ok;
        LogUpstreamStatus(_logger, operation, status);
        return status >= 500 ? SsoTestOutcome.Upstream : SsoTestOutcome.BadToken;
    }

    private static bool IsHttps(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Entra {Operation} call failed: status {StatusCode}")]
    private static partial void LogUpstreamStatus(ILogger logger, string operation, int statusCode);
}
