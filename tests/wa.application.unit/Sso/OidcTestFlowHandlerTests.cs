using System.Text;
using Microsoft.Extensions.Configuration;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Sso;
using wa.application.unit.Organizations;

namespace wa.application.unit.Sso;

/// <summary>T-038-01 (D8): the start and callback handlers of the test sign-in.</summary>
public class OidcTestFlowHandlerTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("test-key-test-key-test-key-test-key-0123");
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));
    private readonly StubMemberStore _members = new();
    private readonly FakeConfigs _configs = new();
    private readonly FakeClient _client = new();
    private readonly SsoStateCookie _cookie;
    private readonly IConfiguration _configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Wa:Url:Api"] = "https://api.test",
        ["Wa:Url:Public"] = "https://app.test",
    }).Build();
    private readonly Guid _userId = Guid.NewGuid();

    public OidcTestFlowHandlerTests() => _cookie = new SsoStateCookie(Key, _time);

    private Task<StartOidcResult> Start(string? mode = "test") =>
        new StartOidcHandler(_members, _configs, _client, _cookie, _configuration).Handle(new StartOidcCommand("acme", _userId, mode), CancellationToken.None);

    // The test flow never reaches the member-only collaborators (accounts, plans, session, events), so they are not wired here; SsoMemberSignInHandlerTests covers them.
    private async Task<string> Complete(string? cookieValue, string? state, Guid? userId, string slug = "acme", string? code = "c", string? error = null) =>
        (await new CompleteOidcHandler(_configs, _client, _cookie, _configuration, null!, null!, null!, null!, null!, null!, null!, _time)
            .Handle(new CompleteOidcCommand(slug, userId, cookieValue, code, state, error), CancellationToken.None)).RedirectUrl;

    private static string QueryValue(string url, string key) =>
        Uri.UnescapeDataString(new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).First(p => p[0] == key)[1]);

    [Fact]
    public async Task Start_BuildsAuthorizeUrl_WithPkceAndCookie()
    {
        var r = await Start();

        Assert.StartsWith("https://idp.test/authorize?", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Equal("client-1", QueryValue(r.RedirectUrl, "client_id"));
        Assert.Equal("code", QueryValue(r.RedirectUrl, "response_type"));
        Assert.Equal("https://api.test/api/v1/auth/sso/oidc/acme/callback", QueryValue(r.RedirectUrl, "redirect_uri"));
        Assert.Equal("openid profile email", QueryValue(r.RedirectUrl, "scope"));
        Assert.Equal("S256", QueryValue(r.RedirectUrl, "code_challenge_method"));
        Assert.Equal(43, QueryValue(r.RedirectUrl, "state").Length);
        Assert.Equal(43, QueryValue(r.RedirectUrl, "nonce").Length);
        Assert.True(_cookie.TryRead(r.CookieValue, out var payload));
        Assert.Equal(FakeEntraIssuer.ChallengeOf(payload.Cv), QueryValue(r.RedirectUrl, "code_challenge"));
        Assert.Equal(QueryValue(r.RedirectUrl, "state"), payload.State);
        Assert.Equal(_userId, payload.Uid);
    }

    [Fact]
    public async Task Start_ModeOtherThanTestOrAbsent_IsNotFound() => await Assert.ThrowsAsync<OrgNotFoundException>(() => Start("member"));

    [Fact]
    public async Task Start_NoConfig_IsNotFound()
    {
        _configs.Config = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Start());
    }

    [Fact]
    public async Task Start_PlainMember_IsForbidden()
    {
        _members.CallerRole = wa.domain.OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Start());
    }

    [Fact]
    public async Task Start_DiscoveryFails_RedirectsToResultPage_WithoutCookie()
    {
        _client.Lookup = new OidcAuthorizeLookup(SsoTestOutcome.Upstream, null);

        var r = await Start();

        Assert.Equal("https://app.test/org/sso-test?outcome=upstream", r.RedirectUrl);
        Assert.Null(r.CookieValue);
    }

    private async Task<(string Cookie, string State)> Started()
    {
        var r = await Start();
        return (r.CookieValue!, QueryValue(r.RedirectUrl, "state"));
    }

    [Fact]
    public async Task Complete_Valid_IsOk_AndRedeemsWithCookieSecrets()
    {
        var (cookie, state) = await Started();

        var url = await Complete(cookie, state, _userId);

        Assert.Equal("https://app.test/org/sso-test?outcome=ok", url);
        Assert.Equal("client-1", _client.RedeemClient);
        Assert.Equal("https://api.test/api/v1/auth/sso/oidc/acme/callback", _client.RedeemRedirect);
    }

    [Fact]
    public async Task Complete_StateMismatch()
    {
        var (cookie, _) = await Started();

        Assert.Equal("https://app.test/org/sso-test?outcome=state_mismatch", await Complete(cookie, "other", _userId));
        Assert.Equal(0, _client.RedeemCalls);
    }

    [Fact]
    public async Task Complete_NoCookie_IsStateMismatch() =>
        Assert.EndsWith("outcome=state_mismatch", await Complete(null, "s", _userId), StringComparison.Ordinal);

    [Fact]
    public async Task Complete_SlugMismatch_IsStateMismatch()
    {
        var (cookie, state) = await Started();

        Assert.EndsWith("outcome=state_mismatch", await Complete(cookie, state, _userId, slug: "other"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Complete_OtherSessionUser_IsStateMismatch()
    {
        var (cookie, state) = await Started();

        Assert.EndsWith("outcome=state_mismatch", await Complete(cookie, state, Guid.NewGuid()), StringComparison.Ordinal);
        Assert.EndsWith("outcome=state_mismatch", await Complete(cookie, state, null), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Complete_ErrorParam_IsBadToken()
    {
        var (cookie, state) = await Started();

        Assert.EndsWith("outcome=bad_token", await Complete(cookie, state, _userId, code: null, error: "access_denied"), StringComparison.Ordinal);
        Assert.Equal(0, _client.RedeemCalls);
    }

    [Fact]
    public async Task Complete_ClientOutcome_IsPassedThrough()
    {
        var (cookie, state) = await Started();
        _client.Redeem = SsoTestOutcome.Upstream;

        Assert.EndsWith("outcome=upstream", await Complete(cookie, state, _userId), StringComparison.Ordinal);
    }

    internal sealed class FakeConfigs : IIdpConfigStore
    {
        public OidcLoginConfig? Config { get; set; } = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), "acme", "contoso.com", "client-1");

        public Task<IReadOnlyList<IdpConfigSummary>> ListAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();

        public Task<IdpConfigSummary> SaveAsync(Guid orgId, byte provider, string tenantId, string clientId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid orgId, byte provider, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();

        public Task<IdpConfigSummary?> SetEnforcedAsync(Guid orgId, byte provider, bool enforced, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();

        public Task<IdpConfigSummary?> SetRequiredGroupAsync(Guid orgId, byte provider, string? requiredGroup, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();

        public List<(Guid Org, string? Email, string Group, string Reason)> Denied { get; } = [];

        public Task WriteSsoLoginDeniedAsync(Guid orgId, string? email, string requiredGroup, string reason, string? ipHash, CancellationToken ct)
        {
            Denied.Add((orgId, email, requiredGroup, reason));
            return Task.CompletedTask;
        }

        public Task<int> CountLinkedMembersAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> CountUnlinkedMembersAsync(Guid orgId, bool excludeAdmins, CancellationToken ct) => throw new NotSupportedException();

        public Task<OidcLoginConfig?> FindOidcBySlugAsync(string slug, CancellationToken ct) => Task.FromResult(slug == "acme" ? Config : null);
    }

    internal sealed class FakeClient : IEntraOidcClient
    {
        public OidcAuthorizeLookup Lookup { get; set; } = new(SsoTestOutcome.Ok, "https://idp.test/authorize");
        public SsoTestOutcome Redeem { get; set; } = SsoTestOutcome.Ok;
        public OidcIdentity? Identity { get; set; }
        public int RedeemCalls { get; private set; }
        public string? RedeemClient { get; private set; }
        public string? RedeemRedirect { get; private set; }

        public Task<OidcAuthorizeLookup> GetAuthorizeEndpointAsync(string tenantId, CancellationToken ct) => Task.FromResult(Lookup);

        public Task<OidcRedeemResult> RedeemAsync(string tenantId, string clientId, string code, string redirectUri, string codeVerifier, string expectedNonce, CancellationToken ct)
        {
            RedeemCalls++;
            RedeemClient = clientId;
            RedeemRedirect = redirectUri;
            return Task.FromResult(new OidcRedeemResult(Redeem, Redeem == SsoTestOutcome.Ok ? Identity : null));
        }
    }
}
