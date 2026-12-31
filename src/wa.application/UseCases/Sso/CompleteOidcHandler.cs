using System.Security.Cryptography;
using System.Text;
using MediatR;
using Microsoft.Extensions.Configuration;
using wa.application.UseCases.Organizations;

namespace wa.application.UseCases.Sso;

/// <summary>
/// US-038-01 (FR-038-1, EC-038-1/2/6, D8): checks the state cookie, redeems the code and validates the id_token. Writes nothing: no session, no user, no event.
/// Always answers with a result-page URL; every failure is a short outcome value, never a raw IdP error.
/// </summary>
/// <param name="configs">Finds the Entra configuration by slug.</param>
/// <param name="client">Redeems the code and validates the token.</param>
/// <param name="cookie">Verifies the state cookie.</param>
/// <param name="configuration">Source of <c>Wa:Url:Api</c> and <c>Wa:Url:Public</c>.</param>
public sealed class CompleteOidcHandler(IIdpConfigStore configs, IEntraOidcClient client, SsoStateCookie cookie, IConfiguration configuration)
    : IRequestHandler<CompleteOidcCommand, string>
{
    private readonly IIdpConfigStore _configs = configs;
    private readonly IEntraOidcClient _client = client;
    private readonly SsoStateCookie _cookie = cookie;
    private readonly IConfiguration _configuration = configuration;

    /// <inheritdoc />
    public async Task<string> Handle(CompleteOidcCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var outcome = await Evaluate(request, cancellationToken);
        return SsoUrls.ResultUri(SsoConfigUrls.Public(_configuration), outcome);
    }

    private async Task<SsoTestOutcome> Evaluate(CompleteOidcCommand request, CancellationToken ct)
    {
        if (!_cookie.TryRead(request.CookieValue, out var payload)) return SsoTestOutcome.StateMismatch;
        if (!string.Equals(payload.Mode, "test", StringComparison.Ordinal)) return SsoTestOutcome.StateMismatch;
        if (!SameText(payload.State, request.State)) return SsoTestOutcome.StateMismatch;
        if (!string.Equals(payload.Slug, request.Slug, StringComparison.Ordinal)) return SsoTestOutcome.StateMismatch;
        if (request.UserId is null || request.UserId.Value != payload.Uid) return SsoTestOutcome.StateMismatch;
        if (!string.IsNullOrEmpty(request.Error) || string.IsNullOrEmpty(request.Code)) return SsoTestOutcome.BadToken;

        var config = await _configs.FindOidcBySlugAsync(request.Slug, ct);
        if (config is null || config.OrgId != payload.OrgId) return SsoTestOutcome.StateMismatch;
        var redirectUri = SsoUrls.CallbackUri(SsoConfigUrls.Api(_configuration), config.Slug);
        return await _client.RedeemAsync(config.TenantId, config.ClientId, request.Code, redirectUri, payload.Cv, payload.Nonce, ct);
    }

    private static bool SameText(string a, string? b) =>
        b is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
