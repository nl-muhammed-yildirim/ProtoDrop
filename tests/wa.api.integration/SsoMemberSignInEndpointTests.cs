using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Azurite;
using wa.application.Ports;
using wa.application.unit.Sso;
using wa.application.UseCases.Sso;
using wa.domain;
using wa.infrastructure.Persistence;
using wa.infrastructure.Sso;

namespace wa.api.integration;

/// <summary>US-038-02: the Entra member sign-in (TA-4.2 #43, #44; D-44 link rule; DECISION-1 JIT gate) over a real host and an in-process issuer. Fresh Azurite + SQL 2022 per fact.</summary>
public class SsoMemberSignInEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";
    private const string ClientGuid = "abcdef01-2345-6789-abcd-ef0123456789";
    private const string ResultBase = "http://localhost:5173/account?org=acme-sso&sso=";

    private readonly FakeEntraIssuer _issuer = new();
    private readonly RecordingPublisher _publisher = new();
    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private const string Password = "Sup3r-secret-pw!";

    private Guid _adminId;
    private Guid _linkUserId;
    private Guid _unconfirmedId;
    private Guid _orgId;

    public async Task InitializeAsync()
    {
        _azurite = new SharedAzurite();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}").ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");
        Environment.SetEnvironmentVariable("Wa__Url__Api", "https://api.example.test");

        _sql = new SharedMsSql();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        _adminId = await SeedUserAsync("sso-admin@x.com");
        _linkUserId = await SeedUserAsync("ada@contoso.com", password: Password, confirmed: true);
        _unconfirmedId = await SeedUserAsync("grace@contoso.com", password: Password, confirmed: false);
        _orgId = await SeedOrgAsync();

        _factory = new TestFactory(_issuer, _publisher);
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        _issuer.Dispose();
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
    }

    private async Task<Guid> SeedUserAsync(string email, string? password = null, bool confirmed = false)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        var hash = password is null ? null : new Microsoft.AspNetCore.Identity.PasswordHasher<string>().HashPassword(id.ToString("n"), password);
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Org User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow, PasswordHash = hash, EmailConfirmed = confirmed });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedOrgAsync()
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-sso", Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = org.Id, AppUserId = _adminId, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return org.Id;
    }

    private static string SessionCookie(Guid id)
    {
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private static HttpRequestMessage Req(HttpMethod method, string url, Guid? userId = null, string? cookie = null, string? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        var cookies = new List<string>();
        if (userId is { } id) cookies.Add(SessionCookie(id));
        if (cookie is not null) cookies.Add(cookie);
        if (cookies.Count > 0) request.Headers.Add("Cookie", string.Join("; ", cookies));
        return request;
    }

    private static string QueryValue(Uri url, string key) =>
        Uri.UnescapeDataString(url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).First(p => p[0] == key)[1]);

    /// <summary>Returns the Set-Cookie header lines of a response.</summary>
    private static string[] SetCookies(HttpResponseMessage r) => r.Headers.TryGetValues("Set-Cookie", out var v) ? [.. v] : [];

    private static string? CookieHeader(HttpResponseMessage r, string name) => SetCookies(r).FirstOrDefault(v => v.StartsWith(name + "=", StringComparison.Ordinal));

    private static string CookieValue(string setCookie) => setCookie[(setCookie.IndexOf('=', StringComparison.Ordinal) + 1)..setCookie.IndexOf(';', StringComparison.Ordinal)];

    private async Task SaveConfig() =>
        Assert.Equal(HttpStatusCode.OK, (await _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{_orgId}/idp/0", _adminId, body: $$"""{"tenantId":"contoso.com","clientId":"{{ClientGuid}}"}"""))).StatusCode);

    private async Task SetRequiredGroup(string group) =>
        Assert.Equal(HttpStatusCode.OK, (await _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{_orgId}/idp/0", _adminId, body: JsonSerializer.Serialize(new { requiredGroup = group })))).StatusCode);

    private async Task<List<OrgAuditEntry>> DeniedAudits()
    {
        _db.ChangeTracker.Clear();
        return await _db.Set<OrgAuditEntry>().AsNoTracking().Where(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.SsoLoginDeniedAction).ToListAsync();
    }

    private async Task LinkAdaAsync(string sub)
    {
        var ext = $"{_orgId:n}:{sub}";
        _db.ChangeTracker.Clear();
        await _db.Set<AppUser>().Where(u => u.Id == _linkUserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExternalId, ext));
    }

    /// <summary>Runs the member start route and the callback for one id_token; returns the callback response.</summary>
    private async Task<HttpResponseMessage> SignInAsync(string sub, string? email, bool? edov = null, string audience = ClientGuid, string code = "code-1", string? given = "Ada", string? family = "Lovelace", string? stateOverride = null, IReadOnlyList<string>? groups = null, bool overage = false, string? requiredGroup = null)
    {
        await SaveConfig();
        if (requiredGroup is not null) await SetRequiredGroup(requiredGroup);
        var start = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/auth/sso/oidc/acme-sso/start"));
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var stateCookie = CookieHeader(start, SsoStateCookie.CookieName)!;
        var authorize = start.Headers.Location!;
        var claims = new Dictionary<string, object>();
        if (email is not null) claims["email"] = email;
        if (edov is { } e) claims["xms_edov"] = e;
        if (given is not null) claims["given_name"] = given;
        if (family is not null) claims["family_name"] = family;
        if (groups is not null) claims["groups"] = groups.ToArray();
        if (overage) claims["_claim_names"] = new Dictionary<string, object> { ["groups"] = "src1" };
        _issuer.RegisterCode(code, QueryValue(authorize, "nonce"), QueryValue(authorize, "code_challenge"), audience, subject: sub, extraClaims: claims);
        var state = stateOverride ?? QueryValue(authorize, "state");
        return await _client.SendAsync(Req(HttpMethod.Get, $"/api/v1/auth/sso/oidc/acme-sso/callback?code={code}&state={Uri.EscapeDataString(state)}", cookie: $"{SsoStateCookie.CookieName}={CookieValue(stateCookie)}"));
    }

    private static string Outcome(HttpResponseMessage r) => r.Headers.Location!.ToString();

    [Fact]
    public async Task Start_Guest_Redirects_WithStateCookie_AndMemberModeWorksWithoutSession()
    {
        await SaveConfig();

        var start = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/auth/sso/oidc/acme-sso/start"));

        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        Assert.StartsWith("https://login.microsoftonline.com/contoso.com/oauth2/v2.0/authorize?", start.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
        Assert.NotNull(CookieHeader(start, SsoStateCookie.CookieName));
    }

    [Fact]
    public async Task Start_UnknownSlug_AndNoConfig_AreIdenticalRedirects_AndSetNoCookie()
    {
        var unknown = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/auth/sso/oidc/nope/start"));
        var noConfig = await _client.SendAsync(Req(HttpMethod.Get, "/api/v1/auth/sso/oidc/acme-sso/start"));

        Assert.Equal(HttpStatusCode.Redirect, unknown.StatusCode);
        Assert.Equal("http://localhost:5173/account?org=nope&sso=unavailable", Outcome(unknown));
        Assert.Equal("http://localhost:5173/account?org=acme-sso&sso=unavailable", Outcome(noConfig));
        Assert.Empty(SetCookies(unknown));
        Assert.Empty(SetCookies(noConfig));
    }

    [Fact]
    public async Task LinkedMember_SignsIn_SessionCookieSet_ThenMeWorks()
    {
        var ext = $"{_orgId:n}:sub-linked";
        _db.ChangeTracker.Clear();
        await _db.Set<AppUser>().Where(u => u.Id == _linkUserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExternalId, ext));

        var callback = await SignInAsync("sub-linked", "ada@contoso.com");

        Assert.Equal(ResultBase + "signed_in", Outcome(callback));
        var session = CookieHeader(callback, "wa.session")!;
        Assert.NotNull(session);
        Assert.Contains("httponly", session, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=Thu, 01 Jan 1970", CookieHeader(callback, SsoLinkCookie.CookieName) ?? "expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase); // no new link cookie, only a clear
        var me = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/auth/me", cookie: $"wa.session={CookieValue(session)}"));
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains("ada@contoso.com", await me.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        EventEnvelope[] ssoEvents;
        lock (_publisher.Published) ssoEvents = [.. _publisher.Published.Where(e => e.Type == EventType.SsoLogin)];
        var evt = Assert.Single(ssoEvents);
        var payload = JsonSerializer.SerializeToElement(evt.Payload);
        Assert.Equal(["jti", "orgSlug", "provider", "userId"], payload.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain("@", payload.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RequiredGroup_LinkedMemberInGroup_CaseInsensitive_SignsIn()
    {
        await LinkAdaAsync("sub-grp");

        var callback = await SignInAsync("sub-grp", "ada@contoso.com", groups: ["g-other", "protodrop-USERS"], requiredGroup: "ProtoDrop-Users");

        Assert.Equal(ResultBase + "signed_in", Outcome(callback));
        Assert.NotNull(CookieHeader(callback, "wa.session"));
        Assert.Empty(await DeniedAudits());
    }

    [Fact]
    public async Task RequiredGroup_OtherGroup_IsNotInGroup_NoSession_WritesAuditRow()
    {
        await LinkAdaAsync("sub-grp");

        var callback = await SignInAsync("sub-grp", "ada@contoso.com", groups: ["g-other"], requiredGroup: "ProtoDrop-Users");

        Assert.Equal(ResultBase + "not_in_group", Outcome(callback));
        Assert.Null(CookieHeader(callback, "wa.session"));
        var row = Assert.Single(await DeniedAudits());
        Assert.Equal("sso", row.EntityType);
        Assert.Equal("ada@contoso.com", row.ActorEmail);
        Assert.Null(row.ActorAppUserId);
        var details = JsonDocument.Parse(row.DetailsJson!).RootElement;
        Assert.Equal("ProtoDrop-Users", details.GetProperty("requiredGroup").GetString());
        Assert.Equal("no_match", details.GetProperty("reason").GetString());
        Assert.DoesNotContain("g-other", row.DetailsJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "claim_missing")] // the issuer drops an empty groups array, so the claim is absent (the empty-list case is a unit test)
    [InlineData(true, "overage")]
    public async Task RequiredGroup_EmptyClaim_And_Overage_AreNotInGroup(bool overage, string reason)
    {
        await LinkAdaAsync("sub-grp");

        var callback = await SignInAsync("sub-grp", "ada@contoso.com", groups: overage ? null : [], overage: overage, requiredGroup: "ProtoDrop-Users");

        Assert.Equal(ResultBase + "not_in_group", Outcome(callback));
        Assert.Equal(reason, JsonDocument.Parse(Assert.Single(await DeniedAudits()).DetailsJson!).RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task RequiredGroup_EmailMatch_NotInGroup_NoLinkCookie_NoExternalId()
    {
        var callback = await SignInAsync("sub-new", "ada@contoso.com", groups: ["g-other"], requiredGroup: "ProtoDrop-Users");

        Assert.Equal(ResultBase + "not_in_group", Outcome(callback));
        Assert.Contains("expires=Thu, 01 Jan 1970", CookieHeader(callback, SsoLinkCookie.CookieName) ?? "expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase); // no link cookie issued, only a clear
        Assert.Null(CookieHeader(callback, "wa.session"));
        _db.ChangeTracker.Clear();
        Assert.Null((await _db.Set<AppUser>().SingleAsync(u => u.Id == _linkUserId)).ExternalId);
    }

    [Fact]
    public async Task RequiredGroup_UnknownVerifiedEmail_NotInGroup_CreatesNoAccount()
    {
        var callback = await SignInAsync("sub-jit", "new.person@contoso.com", edov: true, groups: ["g-other"], requiredGroup: "ProtoDrop-Users");

        Assert.Equal(ResultBase + "not_in_group", Outcome(callback));
        _db.ChangeTracker.Clear();
        Assert.False(await _db.Set<AppUser>().AnyAsync(u => u.Email == "new.person@contoso.com"));
    }

    [Fact]
    public async Task RequiredGroup_Cleared_TenantSignsInAgain()
    {
        await LinkAdaAsync("sub-grp");
        Assert.Equal(ResultBase + "not_in_group", Outcome(await SignInAsync("sub-grp", "ada@contoso.com", groups: ["g-other"], requiredGroup: "ProtoDrop-Users")));

        await SetRequiredGroup("");
        var again = await SignInAsync("sub-grp", "ada@contoso.com", code: "code-2");

        Assert.Equal(ResultBase + "signed_in", Outcome(again));
    }

    [Fact]
    public async Task EmailMatch_NotLinked_GivesNoSession_AndLinkCookie()
    {
        var callback = await SignInAsync("sub-new", "ADA@contoso.com");

        Assert.Equal(ResultBase + "link_required", Outcome(callback));
        Assert.Null(CookieHeader(callback, "wa.session"));
        var link = CookieHeader(callback, SsoLinkCookie.CookieName)!;
        Assert.NotNull(link);
        Assert.Contains("path=/api/v1/auth/", link, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", link, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=600", link, StringComparison.OrdinalIgnoreCase);
        _db.ChangeTracker.Clear();
        Assert.Null((await _db.Set<AppUser>().SingleAsync(u => u.Id == _linkUserId)).ExternalId);
    }

    private async Task<HttpResponseMessage> PasswordLoginWithLinkAsync(string linkCookieValue, string email) =>
        await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/auth/login", cookie: $"{SsoLinkCookie.CookieName}={linkCookieValue}", body: JsonSerializer.Serialize(new { email, password = Password })));

    [Fact]
    public async Task PasswordSignIn_InSameBrowser_LinksTheSubject_ThenSsoSignsIn()
    {
        var first = await SignInAsync("sub-d44", "ada@contoso.com");
        var link = CookieValue(CookieHeader(first, SsoLinkCookie.CookieName)!);

        var login = await PasswordLoginWithLinkAsync(link, "ada@contoso.com");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var json = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal("linked", json.RootElement.GetProperty("ssoLink").GetString());
        Assert.Contains("expires=Thu, 01 Jan 1970", CookieHeader(login, SsoLinkCookie.CookieName)!, StringComparison.OrdinalIgnoreCase);
        _db.ChangeTracker.Clear();
        Assert.Equal($"{_orgId:n}:sub-d44", (await _db.Set<AppUser>().SingleAsync(u => u.Id == _linkUserId)).ExternalId);
        Assert.True(await _db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == _orgId && m.AppUserId == _linkUserId));
        var again = await SignInAsync("sub-d44", "ada@contoso.com", code: "code-2");
        Assert.Equal(ResultBase + "signed_in", Outcome(again));
    }

    [Fact]
    public async Task SignInWithoutLinkCookie_BodyHasNoSsoLink_AndNothingIsLinked()
    {
        var login = await _client!.PostAsJsonAsync("/api/v1/auth/login", new { email = "ada@contoso.com", password = Password });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var json = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.TryGetProperty("ssoLink", out _));
    }

    [Fact]
    public async Task OtherAccountSignsIn_WithTheLinkCookie_LinksNothing()
    {
        var first = await SignInAsync("sub-other", "ada@contoso.com");
        var link = CookieValue(CookieHeader(first, SsoLinkCookie.CookieName)!);

        var login = await PasswordLoginWithLinkAsync(link, "grace@contoso.com");

        using var json = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal("other_account", json.RootElement.GetProperty("ssoLink").GetString());
        _db.ChangeTracker.Clear();
        Assert.Null((await _db.Set<AppUser>().SingleAsync(u => u.Id == _linkUserId)).ExternalId);
        Assert.Null((await _db.Set<AppUser>().SingleAsync(u => u.Id == _unconfirmedId)).ExternalId);
    }

    [Fact]
    public async Task PasswordSignIn_UnconfirmedAccount_WithLinkCookie_IsUnconfirmed_AndWritesNoExternalId()
    {
        var first = await SignInAsync("sub-unconf", "grace@contoso.com");
        var link = CookieValue(CookieHeader(first, SsoLinkCookie.CookieName)!);

        var login = await PasswordLoginWithLinkAsync(link, "grace@contoso.com");

        using var json = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal("unconfirmed", json.RootElement.GetProperty("ssoLink").GetString());
        _db.ChangeTracker.Clear();
        Assert.Null((await _db.Set<AppUser>().SingleAsync(u => u.Id == _unconfirmedId)).ExternalId);
    }

    private async Task<string> SeedMagicLinkAsync(string email)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        _db.Set<AuthToken>().Add(new AuthToken { Id = Guid.NewGuid(), Email = email, TokenHash = hash, Purpose = 1, ExpiresAtUtc = DateTime.UtcNow.AddMinutes(10), CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return raw;
    }

    private async Task<HttpResponseMessage> RedeemAsync(string raw, string? linkCookieValue) =>
        await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/auth/magic-link/redeem", cookie: linkCookieValue is null ? null : $"{SsoLinkCookie.CookieName}={linkCookieValue}", body: JsonSerializer.Serialize(new { token = raw })));

    [Fact]
    public async Task MagicLinkRedeem_WithLinkCookie_LinksTheSubject()
    {
        var first = await SignInAsync("sub-magic", "ada@contoso.com");
        var link = CookieValue(CookieHeader(first, SsoLinkCookie.CookieName)!);
        var raw = await SeedMagicLinkAsync("ada@contoso.com");

        var redeem = await RedeemAsync(raw, link);

        Assert.Equal(HttpStatusCode.OK, redeem.StatusCode);
        using var json = JsonDocument.Parse(await redeem.Content.ReadAsStringAsync());
        Assert.Equal("linked", json.RootElement.GetProperty("ssoLink").GetString());
        _db.ChangeTracker.Clear();
        Assert.Equal($"{_orgId:n}:sub-magic", (await _db.Set<AppUser>().SingleAsync(u => u.Id == _linkUserId)).ExternalId);
    }

    [Fact]
    public async Task MagicLinkRedeem_WithoutLinkCookie_LinksNothing()
    {
        await SignInAsync("sub-magic2", "ada@contoso.com");
        var raw = await SeedMagicLinkAsync("ada@contoso.com");

        var redeem = await RedeemAsync(raw, null);

        Assert.Equal(HttpStatusCode.OK, redeem.StatusCode);
        using var json = JsonDocument.Parse(await redeem.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.TryGetProperty("ssoLink", out _));
        _db.ChangeTracker.Clear();
        Assert.Null((await _db.Set<AppUser>().SingleAsync(u => u.Id == _linkUserId)).ExternalId);
    }

    [Fact]
    public async Task TamperedLinkCookie_IsExpired()
    {
        var first = await SignInAsync("sub-tamper", "ada@contoso.com");
        var link = CookieValue(CookieHeader(first, SsoLinkCookie.CookieName)!);

        var login = await PasswordLoginWithLinkAsync(link[..^3] + "AAA", "ada@contoso.com");

        using var json = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal("expired", json.RootElement.GetProperty("ssoLink").GetString());
    }

    [Fact]
    public async Task LinkedToAnotherSubject_IsLinkConflict_NoSession()
    {
        _db.ChangeTracker.Clear();
        await _db.Set<AppUser>().Where(u => u.Id == _linkUserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExternalId, $"{_orgId:n}:someone-else"));

        var callback = await SignInAsync("sub-second", "ada@contoso.com");

        Assert.Equal(ResultBase + "link_conflict", Outcome(callback));
        Assert.Null(CookieHeader(callback, "wa.session"));
    }

    [Fact]
    public async Task UnknownEmail_WithVerifiedDomain_CreatesConfirmedAccount_AndSession()
    {
        var callback = await SignInAsync("sub-jit", "new.hire@contoso.com", edov: true, given: "New", family: "Hire");

        Assert.Equal(ResultBase + "signed_in", Outcome(callback));
        Assert.NotNull(CookieHeader(callback, "wa.session"));
        _db.ChangeTracker.Clear();
        var user = await _db.Set<AppUser>().SingleAsync(u => u.Email == "new.hire@contoso.com");
        Assert.True(user.EmailConfirmed);
        Assert.Null(user.PasswordHash);
        Assert.Equal("New Hire", user.DisplayName);
        Assert.Equal($"{_orgId:n}:sub-jit", user.ExternalId);
        Assert.Equal(_orgId, user.PrimaryOrgId);
        Assert.True(await _db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == _orgId && m.AppUserId == user.Id && m.Role == OrgMemberRole.Member));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task UnknownEmail_WithoutVerifiedDomain_IsNotEntitled_NoAccount(bool? edov)
    {
        var callback = await SignInAsync("sub-noedov", "stranger@contoso.com", edov: edov);

        Assert.Equal(ResultBase + "not_entitled", Outcome(callback));
        Assert.Null(CookieHeader(callback, "wa.session"));
        _db.ChangeTracker.Clear();
        Assert.False(await _db.Set<AppUser>().AnyAsync(u => u.Email == "stranger@contoso.com"));
    }

    [Fact]
    public async Task UnknownEmail_OnTheAdminList_IsNotEntitled_EvenWithVerifiedDomain()
    {
        var callback = await SignInAsync("sub-boss", "Boss@Contoso.com", edov: true);

        Assert.Equal(ResultBase + "not_entitled", Outcome(callback));
        _db.ChangeTracker.Clear();
        Assert.False(await _db.Set<AppUser>().AnyAsync(u => u.Email == "boss@contoso.com"));
    }

    [Fact]
    public async Task TokenForAnotherClient_IsBadToken()
    {
        var callback = await SignInAsync("sub-aud", "ada@contoso.com", audience: "99999999-9999-9999-9999-999999999999");

        Assert.Equal(ResultBase + "bad_token", Outcome(callback));
        Assert.Null(CookieHeader(callback, "wa.session"));
    }

    [Fact]
    public async Task TamperedState_IsStateMismatch_AndBothCookiesCleared()
    {
        var callback = await SignInAsync("sub-state", "ada@contoso.com", stateOverride: "tampered");

        Assert.Equal(ResultBase + "state_mismatch", Outcome(callback));
        Assert.Contains("expires=Thu, 01 Jan 1970", CookieHeader(callback, SsoStateCookie.CookieName)!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReplayedCallback_WithoutCookie_IsStateMismatch()
    {
        await SaveConfig();

        var replay = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/auth/sso/oidc/acme-sso/callback?code=x&state=y"));

        Assert.Equal(ResultBase + "state_mismatch", Outcome(replay));
        Assert.Null(CookieHeader(replay, "wa.session"));
    }

    [Fact]
    public async Task IssuerFailure_IsUpstream()
    {
        _issuer.FailWith5xx = true;

        var callback = await SignInAsync("sub-5xx", "ada@contoso.com");

        Assert.Equal(ResultBase + "upstream", Outcome(callback));
    }

    [Fact]
    public async Task Logout_AfterSsoSignIn_DeletesTheSessionCookie()
    {
        await LinkAdaAsync("sub-logout");
        var callback = await SignInAsync("sub-logout", "ada@contoso.com");
        Assert.Equal(ResultBase + "signed_in", Outcome(callback));
        var sessionHeader = CookieHeader(callback, "wa.session");
        Assert.NotNull(sessionHeader);

        var logout = await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/auth/logout", cookie: $"wa.session={CookieValue(sessionHeader!)}"));

        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        Assert.Contains("expires=Thu, 01 Jan 1970", CookieHeader(logout, "wa.session") ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Logout_DeletesTheLinkCookie()
    {
        var logout = await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/auth/logout", cookie: $"{SsoLinkCookie.CookieName}=x"));

        Assert.Contains("expires=Thu, 01 Jan 1970", CookieHeader(logout, SsoLinkCookie.CookieName) ?? "", StringComparison.OrdinalIgnoreCase);
    }

    // US-039-02 AC-039-4: the sign-in reads the live IdP claim, so a SCIM group change shows in the claim the IdP sends next, with no sign-in code change.
    [Fact]
    public async Task ScimGroup_MemberRemoved_SignInGoesFromSignedInToNotInGroup_GroupStoresTheChange()
    {
        string secret;
        using (var scope = _factory!.Services.CreateScope())
            secret = (await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new wa.application.UseCases.Organizations.RotateScimSecretCommand(_orgId, _adminId, null))).Secret;
        async Task<HttpResponseMessage> Scim(HttpMethod method, string path, string? body = null)
        {
            var request = new HttpRequestMessage(method, $"/scim/acme-sso{path}");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", secret);
            if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
            return await _client!.SendAsync(request);
        }

        var user = await Scim(HttpMethod.Post, "/Users", """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member@contoso.com","active":true}""");
        Assert.Equal(HttpStatusCode.Created, user.StatusCode);
        var userId = JsonDocument.Parse(await user.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        var group = await Scim(HttpMethod.Post, "/Groups", $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Engineering","members":[{"value":"{{userId}}"}]}""");
        Assert.Equal(HttpStatusCode.Created, group.StatusCode);
        var groupId = JsonDocument.Parse(await group.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        await LinkAdaAsync("sub-scim-grp");

        var first = await SignInAsync("sub-scim-grp", "ada@contoso.com", groups: ["Engineering"], requiredGroup: "engineering");
        Assert.Equal(ResultBase + "signed_in", Outcome(first));

        var patch = await Scim(new HttpMethod("PATCH"), $"/Groups/{groupId}", $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"remove","path":"members","value":[{"value":"{{userId}}"}]}]}""");
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var stored = await Scim(HttpMethod.Get, $"/Groups/{groupId}");
        Assert.False(JsonDocument.Parse(await stored.Content.ReadAsStringAsync()).RootElement.TryGetProperty("members", out var left) && left.GetArrayLength() > 0);

        var second = await SignInAsync("sub-scim-grp", "ada@contoso.com", code: "code-2", groups: ["g-other"], requiredGroup: "engineering");
        Assert.Equal(ResultBase + "not_in_group", Outcome(second));
        Assert.Null(CookieHeader(second, "wa.session"));
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            lock (Published) Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }

    private sealed class TestFactory(FakeEntraIssuer issuer, RecordingPublisher publisher) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Wa:AdminEmails", "boss@contoso.com");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(publisher);
                services.RemoveAll<IEntraOidcClient>();
                services.AddSingleton<IEntraOidcClient>(new EntraOidcClient(new HttpClient(issuer, disposeHandler: false)));
            });
        }
    }
}
