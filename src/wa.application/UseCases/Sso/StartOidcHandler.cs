using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using MediatR;
using Microsoft.Extensions.Configuration;
using wa.application.UseCases.Organizations;

namespace wa.application.UseCases.Sso;

/// <summary>
/// US-038-01 (FR-038-1, D8): builds the authorize redirect for the admin test and for the member sign-in (mode absent). <c>state</c>, <c>nonce</c> and the PKCE verifier are 32 random bytes each (Base64Url); the challenge is S256.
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
    /// <exception cref="OrgNotFoundException">The mode is neither absent nor <c>test</c>, or (test mode) no Entra row exists for the slug or the caller is not a member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is a member without the OrgAdmin role.</exception>
    public async Task<StartOidcResult> Handle(StartOidcCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var member = request.Mode is null;
        if (!member && !string.Equals(request.Mode, "test", StringComparison.Ordinal)) throw new OrgNotFoundException();
        var publicBase = SsoConfigUrls.Public(_configuration);
        var config = await _configs.FindOidcBySlugAsync(request.Slug, cancellationToken);
        if (member)
        {
            // D1: an unknown slug and an org without Entra give the same answer, so the route is not an org-existence oracle.
            if (config is null) return new StartOidcResult(SsoUrls.SignInUri(publicBase, request.Slug, SsoMemberOutcome.Unavailable), null);
        }
        else
        {
            if (config is null || request.UserId is not { } adminId) throw new OrgNotFoundException();
            await OrgAdminAccess.RequireAdminAsync(_members, config.OrgId, adminId, cancellationToken);
        }

        var lookup = await _client.GetAuthorizeEndpointAsync(config.TenantId, cancellationToken);
        if (lookup.Outcome != SsoTestOutcome.Ok || lookup.AuthorizeEndpoint is null)
        {
            var failure = lookup.Outcome == SsoTestOutcome.Ok ? SsoTestOutcome.BadToken : lookup.Outcome;
            return new StartOidcResult(
                member ? SsoUrls.SignInUri(publicBase, config.Slug, failure == SsoTestOutcome.Upstream ? SsoMemberOutcome.Upstream : SsoMemberOutcome.BadToken) : SsoUrls.ResultUri(publicBase, failure),
                null);
        }

        var state = RandomToken();
        var nonce = RandomToken();
        var verifier = RandomToken();
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var redirectUri = SsoUrls.CallbackUri(SsoConfigUrls.Api(_configuration), config.Slug);
        var exp = _cookie.Time.GetUtcNow().Add(SsoStateCookie.Lifetime).ToUnixTimeSeconds();
        var value = _cookie.Issue(new SsoStatePayload(1, config.Slug, config.OrgId, member ? Guid.Empty : request.UserId!.Value, member ? "member" : "test", state, nonce, verifier, exp));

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
