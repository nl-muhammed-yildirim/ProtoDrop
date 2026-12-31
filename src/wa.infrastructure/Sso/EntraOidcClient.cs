using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using wa.application.UseCases.Sso;

namespace wa.infrastructure.Sso;

/// <summary>
/// US-038-01 (FR-038-1, EC-038-2, D8): Microsoft Entra ID over OpenID Connect with a plain <see cref="HttpClient"/>. The Entra authority is a protocol constant.
/// Caches the discovery document per tenant and the JWKS per URI for one hour (successes only; one forced refresh when a key is not found, so a key rotation is absorbed). Public client + PKCE: no client secret. Logs only the upstream status code, never a code, token or tenant.
/// </summary>
public sealed partial class EntraOidcClient : IEntraOidcClient
{
    private const string Authority = "https://login.microsoftonline.com/";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(1);

    private readonly HttpClient _http;
    private readonly ILogger<EntraOidcClient> _logger;
    private readonly IMemoryCache? _cache;

    /// <summary>Initializes a new instance of the <see cref="EntraOidcClient"/> class.</summary>
    /// <param name="http">HTTP client with the 10 s timeout (TA-4.1.7).</param>
    /// <param name="logger">Logger for upstream status codes; defaults to a no-op logger.</param>
    /// <param name="cache">Optional cache for the discovery document and the JWKS; null means no caching.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="http"/> is null.</exception>
    public EntraOidcClient(HttpClient http, ILogger<EntraOidcClient>? logger = null, IMemoryCache? cache = null)
    {
        _cache = cache;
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
    public async Task<OidcRedeemResult> RedeemAsync(string tenantId, string clientId, string code, string redirectUri, string codeVerifier, string expectedNonce, CancellationToken ct)
    {
        try
        {
            var (outcome, config) = await DiscoverAsync(tenantId, ct);
            if (outcome != SsoTestOutcome.Ok || config is null) return Fail(outcome);
            if (!IsHttps(config.TokenEndpoint) || !IsHttps(config.JwksUri) || string.IsNullOrEmpty(config.Issuer)) return Fail(SsoTestOutcome.BadToken);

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
            if (tokenOutcome != SsoTestOutcome.Ok) return Fail(tokenOutcome);
            string? idToken;
            using (var doc = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(ct)))
                idToken = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("id_token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (string.IsNullOrEmpty(idToken)) return Fail(SsoTestOutcome.BadToken);

            var (jwksOutcome, keys) = await GetKeysAsync(config.JwksUri, forceRefresh: false, ct);
            if (jwksOutcome != SsoTestOutcome.Ok || keys is null) return Fail(jwksOutcome);

            var handler = new JsonWebTokenHandler();
            var result = await handler.ValidateTokenAsync(idToken, Parameters(config.Issuer, clientId, keys));
            if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException && _cache is not null)
            {
                // Key rotation: fetch the JWKS once more, bypassing the cache, and validate again.
                var (retryOutcome, fresh) = await GetKeysAsync(config.JwksUri, forceRefresh: true, ct);
                if (retryOutcome != SsoTestOutcome.Ok || fresh is null) return Fail(retryOutcome);
                result = await handler.ValidateTokenAsync(idToken, Parameters(config.Issuer, clientId, fresh));
            }
            if (!result.IsValid) return Fail(SsoTestOutcome.BadToken);
            if (!(result.Claims.TryGetValue("nonce", out var nonce) && nonce is string n && string.Equals(n, expectedNonce, StringComparison.Ordinal)))
                return Fail(SsoTestOutcome.BadToken);

            var identity = ReadIdentity(result.Claims);
            return identity is null ? Fail(SsoTestOutcome.BadToken) : new OidcRedeemResult(SsoTestOutcome.Ok, identity);
        }
        catch (HttpRequestException) { return Fail(SsoTestOutcome.Upstream); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Fail(SsoTestOutcome.Upstream); } // HttpClient timeout
        catch (JsonException) { return Fail(SsoTestOutcome.BadToken); }
        catch (ArgumentException) { return Fail(SsoTestOutcome.BadToken); } // malformed JWKS or discovery content
    }

    private static OidcRedeemResult Fail(SsoTestOutcome outcome) => new(outcome, null);

    private static TokenValidationParameters Parameters(string issuer, string clientId, IList<SecurityKey> keys) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = issuer,
        ValidateAudience = true,
        ValidAudience = clientId,
        ValidateLifetime = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKeys = keys,
        ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
    };

    /// <summary>D3: maps the validated claims to the identity. A missing or empty <c>sub</c> gives null (BadToken).</summary>
    private static OidcIdentity? ReadIdentity(IDictionary<string, object> claims)
    {
        var sub = Text(claims, "sub");
        if (string.IsNullOrEmpty(sub)) return null;
        var email = Text(claims, "email");
        if (!IsAddress(email)) email = Text(claims, "preferred_username");
        if (!IsAddress(email)) email = null;
        var verified = claims.TryGetValue("xms_edov", out var edov) && edov switch
        {
            bool b => b,
            string str => string.Equals(str, "true", StringComparison.OrdinalIgnoreCase) || str == "1",
            JsonElement { ValueKind: JsonValueKind.True } => true,
            _ => false,
        };
        var groups = ReadGroups(claims);
        var overage = groups is null && (claims.ContainsKey("_claim_names") && HasGroupsKey(claims["_claim_names"]) || claims.TryGetValue("hasgroups", out var hg) && IsTrue(hg));
        return new OidcIdentity(sub, email?.Trim().ToLowerInvariant(), Text(claims, "given_name"), Text(claims, "family_name"), Text(claims, "jti") ?? Text(claims, "uti"), verified)
        {
            Groups = groups,
            GroupsOverage = overage,
        };
    }

    /// <summary>US-038-05: reads the <c>groups</c> claim. Null when absent; otherwise the non-blank string items (any other shape gives an empty list).</summary>
    private static List<string>? ReadGroups(IDictionary<string, object> claims)
    {
        if (!claims.TryGetValue("groups", out var raw)) return null;
        var list = new List<string>();
        switch (raw)
        {
            case string single when !string.IsNullOrWhiteSpace(single):
                list.Add(single);
                break;
            case JsonElement { ValueKind: JsonValueKind.Array } array:
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text && !string.IsNullOrWhiteSpace(text)) list.Add(text);
                }

                break;
            case System.Collections.IEnumerable items and not string:
                foreach (var item in items)
                {
                    if (item is string text && !string.IsNullOrWhiteSpace(text)) list.Add(text);
                }

                break;
            default:
                break;
        }

        return list;
    }

    private static bool HasGroupsKey(object? names) => names switch
    {
        IDictionary<string, object> d => d.ContainsKey("groups"),
        JsonElement { ValueKind: JsonValueKind.Object } o => o.TryGetProperty("groups", out _),
        System.Collections.IDictionary legacy => legacy.Contains("groups"),
        _ => false,
    };

    private static bool IsTrue(object? value) => value switch
    {
        bool b => b,
        string s => string.Equals(s, "true", StringComparison.OrdinalIgnoreCase),
        JsonElement { ValueKind: JsonValueKind.True } => true,
        _ => false,
    };

    private static string? Text(IDictionary<string, object> claims, string name) =>
        claims.TryGetValue(name, out var v) && v is string s && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static bool IsAddress(string? value) =>
        value is not null && value.Length <= 320 && System.Net.Mail.MailAddress.TryCreate(value.Trim(), out var a) && a.Address.Equals(value.Trim(), StringComparison.Ordinal);

    private async Task<(SsoTestOutcome Outcome, IList<SecurityKey>? Keys)> GetKeysAsync(string jwksUri, bool forceRefresh, CancellationToken ct)
    {
        var cacheKey = "sso:jwks:" + jwksUri;
        if (!forceRefresh && _cache is not null && _cache.TryGetValue(cacheKey, out string? cached) && cached is not null)
            return (SsoTestOutcome.Ok, new JsonWebKeySet(cached).GetSigningKeys());
        using var response = await _http.GetAsync(new Uri(jwksUri), ct);
        var outcome = Classify(response, "jwks");
        if (outcome != SsoTestOutcome.Ok) return (outcome, null);
        var json = await response.Content.ReadAsStringAsync(ct);
        var keys = new JsonWebKeySet(json).GetSigningKeys(); // throws on malformed content, so only a parseable set is cached
        _cache?.Set(cacheKey, json, CacheTtl);
        return (SsoTestOutcome.Ok, keys);
    }

    private async Task<(SsoTestOutcome Outcome, OpenIdConnectConfiguration? Config)> DiscoverAsync(string tenantId, CancellationToken ct)
    {
        var url = new Uri($"{Authority}{Uri.EscapeDataString(tenantId)}/v2.0/.well-known/openid-configuration");
        var cacheKey = "sso:disc:" + tenantId;
        if (_cache is not null && _cache.TryGetValue(cacheKey, out string? cached) && cached is not null)
            return (SsoTestOutcome.Ok, new OpenIdConnectConfiguration(cached));
        try
        {
            using var response = await _http.GetAsync(url, ct);
            var outcome = Classify(response, "discovery");
            if (outcome != SsoTestOutcome.Ok) return (outcome, null);
            var json = await response.Content.ReadAsStringAsync(ct);
            var parsed = new OpenIdConnectConfiguration(json); // throws on malformed content, so only a parseable document is cached
            _cache?.Set(cacheKey, json, CacheTtl);
            return (SsoTestOutcome.Ok, parsed);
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
