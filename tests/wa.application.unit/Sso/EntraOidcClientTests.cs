using wa.application.UseCases.Sso;
using wa.infrastructure.Sso;

namespace wa.application.unit.Sso;

/// <summary>T-038-01 (EC-038-2, D8): discovery, PKCE redemption and id_token validation against <see cref="FakeEntraIssuer"/>.</summary>
public sealed class EntraOidcClientTests : IDisposable
{
    private const string Tenant = "contoso.onmicrosoft.com";
    private const string ClientId = "11111111-1111-1111-1111-111111111111";
    private const string Verifier = "verifier-verifier-verifier-verifier-verifier-1234";
    private const string Nonce = "nonce-1";

    private readonly FakeEntraIssuer _issuer = new();
    private readonly HttpClient _http;
    private readonly EntraOidcClient _client;

    public EntraOidcClientTests()
    {
        _http = new HttpClient(_issuer) { Timeout = TimeSpan.FromSeconds(10) };
        _client = new EntraOidcClient(_http);
    }

    public void Dispose()
    {
        _http.Dispose();
        _issuer.Dispose();
    }

    private Task<SsoTestOutcome> Redeem(string verifier = Verifier, string nonce = Nonce, HttpClient? http = null) =>
        (http is null ? _client : new EntraOidcClient(http)).RedeemAsync(Tenant, ClientId, "code-1", "https://api.test/cb", verifier, nonce, CancellationToken.None);

    private void Register(string? audience = null, string? issuer = null, DateTimeOffset? expires = null, bool unknownKey = false) =>
        _issuer.RegisterCode("code-1", Nonce, FakeEntraIssuer.ChallengeOf(Verifier), audience ?? ClientId, issuer, expires, unknownKey);

    [Fact]
    public async Task Discovery_ReturnsAuthorizeEndpoint()
    {
        var r = await _client.GetAuthorizeEndpointAsync(Tenant, CancellationToken.None);

        Assert.Equal(SsoTestOutcome.Ok, r.Outcome);
        Assert.Equal($"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/authorize", r.AuthorizeEndpoint);
    }

    [Fact]
    public async Task Discovery_UnknownTenant_IsBadToken()
    {
        _issuer.UnknownTenant = true;

        var r = await _client.GetAuthorizeEndpointAsync(Tenant, CancellationToken.None);

        Assert.Equal(SsoTestOutcome.BadToken, r.Outcome);
        Assert.Null(r.AuthorizeEndpoint);
    }

    [Fact]
    public async Task Redeem_ValidToken_IsOk()
    {
        Register();

        Assert.Equal(SsoTestOutcome.Ok, await Redeem());
    }

    [Fact]
    public async Task Redeem_WrongAudience_IsBadToken()
    {
        Register(audience: "22222222-2222-2222-2222-222222222222");

        Assert.Equal(SsoTestOutcome.BadToken, await Redeem());
    }

    [Fact]
    public async Task Redeem_WrongIssuer_IsBadToken()
    {
        Register(issuer: "https://login.microsoftonline.com/other-tenant/v2.0");

        Assert.Equal(SsoTestOutcome.BadToken, await Redeem());
    }

    [Fact]
    public async Task Redeem_ExpiredToken_IsBadToken()
    {
        Register(expires: DateTimeOffset.UtcNow.AddHours(-2));

        Assert.Equal(SsoTestOutcome.BadToken, await Redeem());
    }

    [Fact]
    public async Task Redeem_SignedWithUnknownKey_IsBadToken()
    {
        Register(unknownKey: true);

        Assert.Equal(SsoTestOutcome.BadToken, await Redeem());
    }

    [Fact]
    public async Task Redeem_NonceMismatch_IsBadToken()
    {
        Register();

        Assert.Equal(SsoTestOutcome.BadToken, await Redeem(nonce: "another-nonce"));
    }

    [Fact]
    public async Task Redeem_PkceMismatch_IsBadToken()
    {
        Register();

        Assert.Equal(SsoTestOutcome.BadToken, await Redeem(verifier: "a-different-verifier-a-different-verifier-a-diff"));
    }

    [Fact]
    public async Task Redeem_TokenEndpoint5xx_IsUpstream()
    {
        Register();
        _issuer.FailWith5xx = true;

        Assert.Equal(SsoTestOutcome.Upstream, await Redeem());
    }

    [Fact]
    public async Task Redeem_DiscoveryRefused_IsBadToken()
    {
        Register();
        _issuer.UnknownTenant = true;

        Assert.Equal(SsoTestOutcome.BadToken, await Redeem());
    }

    [Fact]
    public async Task Redeem_Timeout_IsUpstream()
    {
        Register();
        _issuer.Delay = TimeSpan.FromSeconds(2);
        using var slow = new HttpClient(_issuer) { Timeout = TimeSpan.FromMilliseconds(100) };

        Assert.Equal(SsoTestOutcome.Upstream, await Redeem(http: slow));
    }
}
