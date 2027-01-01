using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.unit.Organizations;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Sso;
using wa.domain;
using wa.domain.Scim;

namespace wa.application.unit.Sso;

/// <summary>US-038-02 (FR-038-1, FR-038-2, D-44, DECISION-1 A): the member branch of the start and callback handlers.</summary>
public class SsoMemberSignInHandlerTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("test-key-test-key-test-key-test-key-0123");
    private static readonly Guid OrgId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private const string ExternalId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa:sub-1";

    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));
    private readonly OidcTestFlowHandlerTests.FakeConfigs _configs = new();
    private readonly OidcTestFlowHandlerTests.FakeClient _client = new();
    private readonly FakeAccounts _accounts = new();
    private readonly FakeUsers _users = new();
    private readonly RecordingEvents _events = new();
    private readonly CapturingLogger<WaTelemetryReporter> _logger = new();
    private readonly SsoStateCookie _state;
    private readonly SsoLinkCookie _link;
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["Wa:Url:Api"] = "https://api.test",
        ["Wa:Url:Public"] = "https://app.test",
    };

    public SsoMemberSignInHandlerTests()
    {
        _state = new SsoStateCookie(Key, _time);
        _link = new SsoLinkCookie(Key, _time);
        _client.Identity = new OidcIdentity("sub-1", "ada@contoso.com", "Ada", "Lovelace", "jti-1", false);
    }

    private IConfiguration Config() => new ConfigurationBuilder().AddInMemoryCollection(_settings).Build();

    private Task<StartOidcResult> Start(string slug = "acme", string? mode = null) =>
        new StartOidcHandler(new StubMemberStore(), _configs, _client, _state, Config()).Handle(new StartOidcCommand(slug, null, mode), CancellationToken.None);

    private Task<CompleteOidcResult> Complete(string? cookie, string? state, Guid? userId = null, string slug = "acme", string? code = "c", string? error = null) =>
        new CompleteOidcHandler(_configs, _client, _state, Config(), _users, _accounts, new FakePlans(), _link, new FakeMinter(), _events, new WaTelemetryReporter(_logger, [1, 2, 3]), _time)
            .Handle(new CompleteOidcCommand(slug, userId, cookie, code, state, error), CancellationToken.None);

    private async Task<CompleteOidcResult> Run()
    {
        var start = await Start();
        var state = Uri.UnescapeDataString(new Uri(start.RedirectUrl).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).First(p => p[0] == "state")[1]);
        return await Complete(start.CookieValue, state);
    }

    private static AppUser User(string? externalId = null, bool deleted = false) => new()
    {
        Id = Guid.NewGuid(),
        Email = "ada@contoso.com",
        EmailConfirmed = true,
        DisplayName = "Ada",
        Theme = "system",
        PlanId = Guid.NewGuid(),
        ExternalId = externalId,
        DeletedAtUtc = deleted ? DateTime.UtcNow : null,
    };

    [Fact]
    public async Task Start_Member_RedirectsToIdp_WithStateCookieOfModeMember()
    {
        var r = await Start();

        Assert.StartsWith("https://idp.test/authorize?", r.RedirectUrl, StringComparison.Ordinal);
        Assert.True(_state.TryRead(r.CookieValue, out var payload));
        Assert.Equal("member", payload.Mode);
        Assert.Equal(Guid.Empty, payload.Uid);
    }

    [Fact]
    public async Task Start_UnknownSlug_AndNoConfig_AreByteIdentical_WithNoCookie()
    {
        var unknown = await Start("nope");
        _configs.Config = null;
        var noConfig = await Start("nope");

        Assert.Equal("https://app.test/account?org=nope&sso=unavailable", unknown.RedirectUrl);
        Assert.Equal(unknown.RedirectUrl, noConfig.RedirectUrl);
        Assert.Null(unknown.CookieValue);
        Assert.Null(noConfig.CookieValue);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Start_Member_DiscoveryFailure_IsUpstream()
    {
        _client.Lookup = new OidcAuthorizeLookup(SsoTestOutcome.Upstream, null);

        var r = await Start();

        Assert.Equal("https://app.test/account?org=acme&sso=upstream", r.RedirectUrl);
        Assert.Null(r.CookieValue);
    }

    [Fact]
    public async Task Start_TestModeWithoutSession_IsNotFound() =>
        await Assert.ThrowsAsync<wa.application.UseCases.Organizations.OrgNotFoundException>(() => Start(mode: "test"));

    [Fact]
    public async Task Linked_SignsIn_WithSessionAndEventAndNoLinkCookie()
    {
        var user = User(ExternalId);
        _accounts.ByExternalId = user;

        var r = await Run();

        Assert.Equal("https://app.test/account?org=acme&sso=signed_in", r.RedirectUrl);
        Assert.Equal("session-" + user.Id, r.SessionToken);
        Assert.Null(r.LinkCookieValue);
        var e = Assert.Single(_events.Published);
        Assert.Equal(EventType.SsoLogin, e.Type);
        Assert.Equal(OrgId.ToString("n"), e.PartitionKey);
        Assert.Equal(["orgSlug", "userId", "provider", "jti"], e.Payload!.GetType().GetProperties().Select(p => p.Name));
        Assert.Contains(_logger.Entries, x => x.Message == "sso_login acme");
    }

    [Fact]
    public async Task Linked_WithDifferentEmail_StillSignsIn_LinkWins()
    {
        _accounts.ByExternalId = User(ExternalId);
        _client.Identity = _client.Identity! with { Email = "someone-else@contoso.com" };

        Assert.EndsWith("sso=signed_in", (await Run()).RedirectUrl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmailMatch_Unlinked_RequiresLink_WithCookieForThatUser_AndNoSession()
    {
        var user = User();
        _users.ByEmail = user;

        var r = await Run();

        Assert.Equal("https://app.test/account?org=acme&sso=link_required", r.RedirectUrl);
        Assert.Null(r.SessionToken);
        Assert.True(_link.TryRead(r.LinkCookieValue, out var p));
        Assert.Equal(user.Id, p.Uid);
        Assert.Equal(ExternalId, p.Ext);
        Assert.Equal("acme", p.Slug);
        Assert.Empty(_events.Published);
        Assert.Empty(_logger.Entries);
        Assert.Null(_accounts.Linked);
    }

    [Fact]
    public async Task EmailMatch_LinkedToAnotherSubject_IsLinkConflict()
    {
        _users.ByEmail = User("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa:other");

        var r = await Run();

        Assert.EndsWith("sso=link_conflict", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(r.LinkCookieValue);
        Assert.Contains(_logger.Entries, x => x.Message == "sso_login_failed acme not_entitled");
    }

    [Fact]
    public async Task DeletedLinkedAccount_IsNotEntitled()
    {
        _accounts.ByExternalId = User(ExternalId, deleted: true);

        var r = await Run();

        Assert.EndsWith("sso=not_entitled", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(r.SessionToken);
    }

    [Fact]
    public async Task DeletedEmailMatch_IsNotEntitled()
    {
        _users.ByEmail = User(deleted: true);

        Assert.EndsWith("sso=not_entitled", (await Run()).RedirectUrl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownEmail_WithoutVerifiedDomain_IsNotEntitled_NoAccountCreated()
    {
        var r = await Run();

        Assert.EndsWith("sso=not_entitled", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(_accounts.Created);
    }

    [Fact]
    public async Task UnknownEmail_WithVerifiedDomain_CreatesConfirmedAccount_AndSignsIn()
    {
        _client.Identity = _client.Identity! with { EmailDomainVerified = true };

        var r = await Run();

        Assert.EndsWith("sso=signed_in", r.RedirectUrl, StringComparison.Ordinal);
        var u = _accounts.Created!;
        Assert.Equal("ada@contoso.com", u.Email);
        Assert.True(u.EmailConfirmed);
        Assert.Null(u.PasswordHash);
        Assert.Equal("Ada Lovelace", u.DisplayName);
        Assert.Equal(OrgId, u.PrimaryOrgId);
        Assert.Equal(ExternalId, u.ExternalId);
        Assert.Contains(_logger.Entries, x => x.Message == "user_created");
        Assert.Single(_events.Published);
    }

    [Fact]
    public async Task Jit_WithInactiveScimResource_PublishesUserSynced()
    {
        _client.Identity = _client.Identity! with { EmailDomainVerified = true };
        _accounts.ScimDeactivatedId = Guid.NewGuid();

        await Run();

        var e = Assert.Single(_events.Published, e => e.Type == EventType.ScimUserSynced);
        Assert.Equal(OrgId.ToString("n"), e.PartitionKey);
        var payload = JsonSerializer.SerializeToElement(e.Payload);
        Assert.Equal(_accounts.ScimDeactivatedId, payload.GetProperty("userId").GetGuid());
        Assert.Equal(ScimProtocol.ActionDeactivated, payload.GetProperty("action").GetString());
    }

    [Fact]
    public async Task Jit_WithoutNames_UsesEmailLocalPart()
    {
        _client.Identity = _client.Identity! with { EmailDomainVerified = true, GivenName = null, FamilyName = null };

        await Run();

        Assert.Equal("ada", _accounts.Created!.DisplayName);
    }

    [Theory]
    [InlineData("Wa:AdminEmails", "Ada@Contoso.com")]
    [InlineData("Wa:OperatorEmails", "x@y.com, ADA@contoso.com")]
    public async Task Jit_ForPlatformAdminOrOperatorAddress_IsNotEntitled(string key, string value)
    {
        _settings[key] = value;
        _client.Identity = _client.Identity! with { EmailDomainVerified = true };

        Assert.EndsWith("sso=not_entitled", (await Run()).RedirectUrl, StringComparison.Ordinal);
        Assert.Null(_accounts.Created);
    }

    [Fact]
    public async Task Jit_LostEmailRace_BecomesLinkRequired()
    {
        _client.Identity = _client.Identity! with { EmailDomainVerified = true };
        _accounts.CreateResult = false;
        _users.AfterFirstLookup = User();

        var r = await Run();

        Assert.EndsWith("sso=link_required", r.RedirectUrl, StringComparison.Ordinal);
        Assert.NotNull(r.LinkCookieValue);
    }

    [Fact]
    public async Task NoEmailClaim_IsNotEntitled()
    {
        _client.Identity = _client.Identity! with { Email = null, EmailDomainVerified = true };

        Assert.EndsWith("sso=not_entitled", (await Run()).RedirectUrl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IssuerFailure_IsUpstream()
    {
        _client.Redeem = SsoTestOutcome.Upstream;

        var r = await Run();

        Assert.EndsWith("sso=upstream", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Contains(_logger.Entries, x => x.Message == "sso_login_failed acme upstream");
    }

    [Fact]
    public async Task WrongAudience_IsBadToken()
    {
        _client.Redeem = SsoTestOutcome.BadToken;

        var r = await Run();

        Assert.EndsWith("sso=bad_token", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Contains(_logger.Entries, x => x.Message == "sso_login_failed acme bad_token");
    }

    [Fact]
    public async Task ErrorParam_IsBadToken_WithoutRedeeming()
    {
        var start = await Start();
        var state = Uri.UnescapeDataString(new Uri(start.RedirectUrl).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).First(p => p[0] == "state")[1]);

        var r = await Complete(start.CookieValue, state, code: null, error: "access_denied");

        Assert.EndsWith("sso=bad_token", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Equal(0, _client.RedeemCalls);
    }

    [Fact]
    public async Task StateMismatch_WithCookie_IsStateMismatch()
    {
        var start = await Start();

        var r = await Complete(start.CookieValue, "other");

        Assert.EndsWith("sso=state_mismatch", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Equal(0, _client.RedeemCalls);
    }

    [Fact]
    public async Task NoCookie_Guest_GetsMemberStateMismatch_WithUnknownSlug()
    {
        var r = await Complete(null, "s");

        Assert.Equal("https://app.test/account?org=acme&sso=state_mismatch", r.RedirectUrl);
        Assert.Contains(_logger.Entries, x => x.Message == "sso_login_failed unknown state_mismatch");
    }

    [Fact]
    public async Task NoCookie_SignedInCaller_GetsTestResultUrl()
    {
        var r = await Complete(null, "s", Guid.NewGuid());

        Assert.Equal("https://app.test/org/sso-test?outcome=state_mismatch", r.RedirectUrl);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task ExistingSession_IsNeverProof_ForLinking()
    {
        _users.ByEmail = User();
        var start = await Start();
        var state = Uri.UnescapeDataString(new Uri(start.RedirectUrl).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).First(p => p[0] == "state")[1]);

        var r = await Complete(start.CookieValue, state, userId: _users.ByEmail!.Id);

        Assert.EndsWith("sso=link_required", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(r.SessionToken);
        Assert.Null(_accounts.Linked);
    }

    private AppUser ScimUser(Guid? org = null)
    {
        var u = User();
        u.EmailConfirmed = false;
        u.ProvisioningSource = wa.domain.Scim.ProvisioningSource.Scim;
        u.PrimaryOrgId = org ?? OrgId;
        return u;
    }

    [Fact]
    public async Task ScimCreated_VerifiedDomain_SignsInWithoutLinkCookie()
    {
        _users.ByEmail = ScimUser();
        _client.Identity = _client.Identity! with { EmailDomainVerified = true };

        var r = await Run();

        Assert.EndsWith("sso=signed_in", r.RedirectUrl, StringComparison.Ordinal);
        Assert.NotNull(r.SessionToken);
        Assert.Null(r.LinkCookieValue);
        Assert.Equal((_users.ByEmail!.Id, ExternalId), _accounts.ScimLinked);
    }

    [Fact]
    public async Task ScimCreated_UnverifiedDomain_NeedsLinkCookie()
    {
        _users.ByEmail = ScimUser();

        var r = await Run();

        Assert.EndsWith("sso=link_required", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(r.SessionToken);
        Assert.Null(_accounts.ScimLinked);
    }

    [Fact]
    public async Task ScimCreated_OfAnotherOrg_NeedsLinkCookie()
    {
        _users.ByEmail = ScimUser(Guid.NewGuid());
        _client.Identity = _client.Identity! with { EmailDomainVerified = true };

        var r = await Run();

        Assert.EndsWith("sso=link_required", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(_accounts.ScimLinked);
    }

    [Fact]
    public async Task Deprovisioned_IsNotEntitled()
    {
        var u = ScimUser();
        u.DeprovisionedAtUtc = DateTime.UtcNow;
        _users.ByEmail = u;
        _client.Identity = _client.Identity! with { EmailDomainVerified = true };

        var r = await Run();

        Assert.EndsWith("sso=not_entitled", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(r.SessionToken);
        Assert.Null(_accounts.ScimLinked);
    }

    private const string Group = "ProtoDrop-Users";

    private void Require(params string[] groups)
    {
        _configs.Config = _configs.Config! with { RequiredGroup = Group };
        _client.Identity = _client.Identity! with { Groups = groups };
    }

    [Fact]
    public async Task Group_InGroup_CaseInsensitive_SignsIn()
    {
        _accounts.ByExternalId = User(ExternalId);
        Require("other", "protodrop-USERS");

        Assert.EndsWith("sso=signed_in", (await Run()).RedirectUrl, StringComparison.Ordinal);
        Assert.Empty(_configs.Denied);
    }

    [Fact]
    public async Task Group_LinkedButNotInGroup_IsNotInGroup_NoSession_AuditRow_AndTelemetry()
    {
        _accounts.ByExternalId = User(ExternalId);
        Require("other");

        var r = await Run();

        Assert.EndsWith("sso=not_in_group", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(r.SessionToken);
        Assert.Empty(_events.Published);
        var d = Assert.Single(_configs.Denied);
        Assert.Equal((OrgId, "ada@contoso.com", Group, "no_match"), d);
        Assert.Contains(_logger.Entries, x => x.Message == "sso_login_failed acme not_entitled");
    }

    [Fact]
    public async Task Group_EmailMatchNotInGroup_IssuesNoLinkCookie()
    {
        _users.ByEmail = User();
        Require("other");

        var r = await Run();

        Assert.EndsWith("sso=not_in_group", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(r.LinkCookieValue);
    }

    [Fact]
    public async Task Group_UnknownVerifiedEmailNotInGroup_CreatesNoAccount()
    {
        _client.Identity = _client.Identity! with { EmailDomainVerified = true };
        Require();

        var r = await Run();

        Assert.EndsWith("sso=not_in_group", r.RedirectUrl, StringComparison.Ordinal);
        Assert.Null(_accounts.Created);
        Assert.Equal("no_match", Assert.Single(_configs.Denied).Reason);
    }

    [Fact]
    public async Task Group_Overage_IsDeniedWithOverageReason()
    {
        _accounts.ByExternalId = User(ExternalId);
        Require();
        _client.Identity = _client.Identity! with { Groups = null, GroupsOverage = true };

        Assert.EndsWith("sso=not_in_group", (await Run()).RedirectUrl, StringComparison.Ordinal);
        Assert.Equal("overage", Assert.Single(_configs.Denied).Reason);
    }

    [Fact]
    public async Task Group_NotRequired_AndNoClaim_StillSignsIn()
    {
        _accounts.ByExternalId = User(ExternalId);

        Assert.EndsWith("sso=signed_in", (await Run()).RedirectUrl, StringComparison.Ordinal);
    }

    internal sealed class FakeAccounts : ISsoAccountStore
    {
        public AppUser? ByExternalId { get; set; }
        public AppUser? Created { get; private set; }
        public (Guid UserId, string Ext)? Linked { get; set; }
        public bool CreateResult { get; set; } = true;
        public SsoLinkOutcome LinkResult { get; set; } = SsoLinkOutcome.Linked;
        public bool ScimLinkResult { get; set; } = true;
        public Guid? ScimDeactivatedId { get; set; }
        public (Guid UserId, string Ext)? ScimLinked { get; private set; }

        public Task<bool> LinkScimProvisionedAsync(Guid userId, Guid orgId, string externalId, DateTime nowUtc, CancellationToken ct)
        {
            if (ScimLinkResult) ScimLinked = (userId, externalId);
            return Task.FromResult(ScimLinkResult);
        }

        public Task<AppUser?> FindByExternalIdAsync(string externalId, CancellationToken ct) => Task.FromResult(ByExternalId?.ExternalId == externalId ? ByExternalId : null);

        public Task<SsoLinkResult> LinkAsync(Guid userId, Guid orgId, string externalId, DateTime nowUtc, CancellationToken ct)
        {
            if (LinkResult == SsoLinkOutcome.Linked) Linked = (userId, externalId);
            return Task.FromResult(new SsoLinkResult(LinkResult, ScimDeactivatedId));
        }

        public Task<SsoJitResult> CreateJitAsync(AppUser user, Guid orgId, DateTime nowUtc, CancellationToken ct)
        {
            if (CreateResult) Created = user;
            return Task.FromResult(new SsoJitResult(CreateResult, CreateResult ? ScimDeactivatedId : null));
        }
    }

    private sealed class FakeUsers : IAppUserStore
    {
        private int _lookups;
        public AppUser? ByEmail { get; set; }
        public AppUser? AfterFirstLookup { get; set; }

        public Task<AppUser?> FindByEmailAsync(string lowercasedEmail, CancellationToken ct)
        {
            var result = _lookups++ == 0 ? ByEmail : AfterFirstLookup ?? ByEmail;
            return Task.FromResult(result?.Email == lowercasedEmail ? result : null);
        }

        public Task CreateAsync(AppUser user, CancellationToken ct) => throw new NotSupportedException();
        public Task<AppUser?> GetByIdAsync(Guid userId, CancellationToken ct) => throw new NotSupportedException();
        public Task UpdateProfileAsync(Guid userId, string? displayName, string? theme, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> ConfirmEmailAndClearPasswordAsync(Guid userId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<DateTime?> GetSessionsValidAfterUtcAsync(Guid userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SoftDeleteWithReHomeAsync(Guid userId, DateTime deletedAtUtc, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakePlans : IPlansStore
    {
        private readonly Plan _plan = new() { Id = Guid.NewGuid(), Code = "free", Name = "Free" };
        public Task<Plan> GetAsync(string planCode, CancellationToken cancellationToken) => Task.FromResult(_plan);
        public Task<Plan?> GetByIdAsync(Guid planId, CancellationToken cancellationToken) => Task.FromResult<Plan?>(_plan);
    }

    private sealed class FakeMinter : ISessionTokenMinter
    {
        public string Mint(Guid userId) => "session-" + userId;
        public (Guid UserId, DateTime ExpUtc, DateTime IssuedAtUtc)? Parse(string? token) => throw new NotSupportedException();
        public bool NeedsRenewal(DateTime expUtc, DateTime nowUtc) => throw new NotSupportedException();
    }

    internal sealed class RecordingEvents : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
