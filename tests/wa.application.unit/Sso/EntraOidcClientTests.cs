using Microsoft.Extensions.Caching.Memory;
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

    private async Task<SsoTestOutcome> Redeem(string verifier = Verifier, string nonce = Nonce, HttpClient? http = null) =>
        (await RedeemFull(verifier, nonce, http)).Outcome;

    private Task<OidcRedeemResult> RedeemFull(string verifier = Verifier, string nonce = Nonce, HttpClient? http = null, EntraOidcClient? client = null) =>
        (client ?? (http is null ? _client : new EntraOidcClient(http))).RedeemAsync(Tenant, ClientId, "code-1", "https://api.test/cb", verifier, nonce, CancellationToken.None);

    private void Register(string? audience = null, string? issuer = null, DateTimeOffset? expires = null, bool unknownKey = false, string subject = "subject-1", Dictionary<string, object>? claims = null) =>
        _issuer.RegisterCode("code-1", Nonce, FakeEntraIssuer.ChallengeOf(Verifier), audience ?? ClientId, issuer, expires, unknownKey, subject, claims);

    [Fact]
    public async Task Redeem_MapsClaims_ToIdentity()
    {
        Register(subject: "sub-9", claims: new() { ["email"] = "Ada@Contoso.com", ["given_name"] = "Ada", ["family_name"] = "Lovelace", ["jti"] = "tok-1", ["xms_edov"] = true });

        var r = await RedeemFull();

        Assert.Equal(SsoTestOutcome.Ok, r.Outcome);
        Assert.Equal(new OidcIdentity("sub-9", "ada@contoso.com", "Ada", "Lovelace", "tok-1", true), r.Identity);
    }

    [Fact]
    public async Task Redeem_EmailFallsBackToPreferredUsername_AndTokenIdToUti()
    {
        Register(claims: new() { ["preferred_username"] = "ada@contoso.com", ["uti"] = "uti-1" });

        var r = await RedeemFull();

        Assert.Equal("ada@contoso.com", r.Identity!.Email);
        Assert.Equal("uti-1", r.Identity.TokenId);
        Assert.False(r.Identity.EmailDomainVerified);
    }

    [Fact]
    public async Task Redeem_MapsGroupsClaim()
    {
        Register(claims: new() { ["groups"] = new[] { "g-1", "ProtoDrop-Users" } });

        var r = await RedeemFull();

        Assert.Equal(["g-1", "ProtoDrop-Users"], r.Identity!.Groups);
        Assert.False(r.Identity.GroupsOverage);
    }

    [Fact]
    public async Task Redeem_NoGroupsClaim_GivesNullGroups_AndNoOverage()
    {
        Register();

        var r = await RedeemFull();

        Assert.Null(r.Identity!.Groups);
        Assert.False(r.Identity.GroupsOverage);
    }

    [Fact]
    public async Task Redeem_ClaimNamesWithGroups_IsOverage()
    {
        Register(claims: new() { ["_claim_names"] = new Dictionary<string, object> { ["groups"] = "src1" } });

        var r = await RedeemFull();

        Assert.Null(r.Identity!.Groups);
        Assert.True(r.Identity.GroupsOverage);
    }

    [Fact]
    public async Task Redeem_PreferredUsernameNotAnAddress_GivesNoEmail()
    {
        Register(claims: new() { ["preferred_username"] = "not-an-address" });

        Assert.Null((await RedeemFull()).Identity!.Email);
    }

    [Fact]
    public async Task Redeem_EdovAsText_IsTrue()
    {
        Register(claims: new() { ["xms_edov"] = "true" });

        Assert.True((await RedeemFull()).Identity!.EmailDomainVerified);
    }

    [Fact]
    public async Task Redeem_MissingSub_IsBadToken()
    {
        Register(subject: "");

        var r = await RedeemFull();

        Assert.Equal(SsoTestOutcome.BadToken, r.Outcome);
        Assert.Null(r.Identity);
    }

    [Fact]
    public async Task Redeem_WithCache_SecondRedeemDoesNotRefetchDiscoveryOrJwks()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var cached = new EntraOidcClient(_http, null, cache);
        Register();
        Assert.Equal(SsoTestOutcome.Ok, (await RedeemFull(client: cached)).Outcome);
        var afterFirst = _issuer.RequestCount; // discovery + token + jwks

        Assert.Equal(SsoTestOutcome.Ok, (await RedeemFull(client: cached)).Outcome);

        Assert.Equal(afterFirst + 1, _issuer.RequestCount); // only the token call
    }

    [Fact]
    public async Task Redeem_WithCache_UnknownKey_RefreshesJwksOnceThenFails()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var cached = new EntraOidcClient(_http, null, cache);
        Register();
        await RedeemFull(client: cached);
        Register(unknownKey: true);
        var before = _issuer.RequestCount;

        var r = await RedeemFull(client: cached);

        Assert.Equal(SsoTestOutcome.BadToken, r.Outcome);
        Assert.Equal(before + 2, _issuer.RequestCount); // token call + one forced JWKS refresh
    }

    [Fact]
    public async Task Redeem_WithCache_FailedDiscoveryIsNotCached()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var cached = new EntraOidcClient(_http, null, cache);
        Register();
        _issuer.UnknownTenant = true;
        Assert.Equal(SsoTestOutcome.BadToken, (await RedeemFull(client: cached)).Outcome);
        _issuer.UnknownTenant = false;

        Assert.Equal(SsoTestOutcome.Ok, (await RedeemFull(client: cached)).Outcome);
    }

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
