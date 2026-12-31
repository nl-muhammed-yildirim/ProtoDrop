using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using MediatR;
using Microsoft.Extensions.Configuration;
using wa.application.UseCases.Organizations;

namespace wa.application.UseCases.Sso;

/// <summary>
/// US-038-01 (FR-038-1, D8): builds the authorize redirect for the admin test. <c>state</c>, <c>nonce</c> and the PKCE verifier are 32 random bytes each (Base64Url); the challenge is S256.
/// </summary>
/// <param name="members">Reads the caller's role.</param>
/// <param name="configs">Finds the Entra configuration by slug.</param>
/// <param name="client">Reads the discovery document.</param>
/// <param name="cookie">Signs the state cookie.</param>
/// <param name="configuration">Source of <c>Wa:Url:Api</c> and <c>Wa:Url:Public</c>.</param>
public sealed class StartOidcHandler(IOrgMemberStore members, IIdpConfigStore configs, IEntraOidcClient client, SsoStateCookie cookie, IConfiguration configuration)
    : IRequestHandler<StartOidcCommand, StartOidcResult>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IIdpConfigStore _configs = configs;
    private readonly IEntraOidcClient _client = client;
    private readonly SsoStateCookie _cookie = cookie;
    private readonly IConfiguration _configuration = configuration;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The mode is not <c>test</c>, no Entra row exists for the slug, or the caller is not a member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is a member without the OrgAdmin role.</exception>
    public async Task<StartOidcResult> Handle(StartOidcCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.Equals(request.Mode, "test", StringComparison.Ordinal)) throw new OrgNotFoundException();
        var config = await _configs.FindOidcBySlugAsync(request.Slug, cancellationToken) ?? throw new OrgNotFoundException();
        await OrgAdminAccess.RequireAdminAsync(_members, config.OrgId, request.UserId, cancellationToken);

        var publicBase = SsoConfigUrls.Public(_configuration);
        var lookup = await _client.GetAuthorizeEndpointAsync(config.TenantId, cancellationToken);
        if (lookup.Outcome != SsoTestOutcome.Ok || lookup.AuthorizeEndpoint is null)
            return new StartOidcResult(SsoUrls.ResultUri(publicBase, lookup.Outcome == SsoTestOutcome.Ok ? SsoTestOutcome.BadToken : lookup.Outcome), null);

        var state = RandomToken();
        var nonce = RandomToken();
        var verifier = RandomToken();
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var redirectUri = SsoUrls.CallbackUri(SsoConfigUrls.Api(_configuration), config.Slug);
        var exp = _cookie.Time.GetUtcNow().Add(SsoStateCookie.Lifetime).ToUnixTimeSeconds();
        var value = _cookie.Issue(new SsoStatePayload(1, config.Slug, config.OrgId, request.UserId, "test", state, nonce, verifier, exp));

        var query = new (string Key, string Value)[]
        {
            ("client_id", config.ClientId),
            ("response_type", "code"),
            ("redirect_uri", redirectUri),
            ("response_mode", "query"),
            ("scope", "openid profile email"),
            ("state", state),
            ("nonce", nonce),
            ("code_challenge", challenge),
            ("code_challenge_method", "S256"),
        };
        var qs = string.Join('&', query.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        var separator = lookup.AuthorizeEndpoint.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return new StartOidcResult(lookup.AuthorizeEndpoint + separator + qs, value);
    }

    private static string RandomToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
}
