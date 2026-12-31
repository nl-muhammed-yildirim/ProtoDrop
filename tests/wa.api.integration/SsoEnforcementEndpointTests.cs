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

/// <summary>US-038-04 (FR-038-5, AC-038-3): "Require SSO" over a real host and an in-process issuer. Fresh Azurite + SQL 2022 per fact.</summary>
public class SsoEnforcementEndpointTests : IAsyncLifetime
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
    private Guid _memberId;
    private Guid _linkerId;
    private Guid _outsiderId;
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

        _adminId = await SeedUserAsync("sso-admin@x.com", password: Password, confirmed: true);
        _memberId = await SeedUserAsync("ada@contoso.com", password: Password, confirmed: true);
        _linkerId = await SeedUserAsync("linker@contoso.com", password: Password, confirmed: true);
        _unconfirmedId = await SeedUserAsync("grace@contoso.com", password: Password, confirmed: false);
        _outsiderId = await SeedUserAsync("outsider@x.com", password: Password, confirmed: true);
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
        foreach (var id in new[] { _memberId, _linkerId, _unconfirmedId })
            _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = org.Id, AppUserId = id, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        await _db.Set<AppUser>().Where(u => u.Id == _adminId || u.Id == _memberId || u.Id == _linkerId || u.Id == _unconfirmedId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryOrgId, org.Id));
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

    /// <summary>Runs the member start route and the callback for one id_token; returns the callback response.</summary>
    private async Task<HttpResponseMessage> SignInAsync(string sub, string? email, bool? edov = null, string audience = ClientGuid, string code = "code-1", string? given = "Ada", string? family = "Lovelace", string? stateOverride = null)
    {
        await SaveConfig();
        var start = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/auth/sso/oidc/acme-sso/start"));
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var stateCookie = CookieHeader(start, SsoStateCookie.CookieName)!;
        var authorize = start.Headers.Location!;
        var claims = new Dictionary<string, object>();
        if (email is not null) claims["email"] = email;
        if (edov is { } e) claims["xms_edov"] = e;
        if (given is not null) claims["given_name"] = given;
        if (family is not null) claims["family_name"] = family;
        _issuer.RegisterCode(code, QueryValue(authorize, "nonce"), QueryValue(authorize, "code_challenge"), audience, subject: sub, extraClaims: claims);
        var state = stateOverride ?? QueryValue(authorize, "state");
        return await _client.SendAsync(Req(HttpMethod.Get, $"/api/v1/auth/sso/oidc/acme-sso/callback?code={code}&state={Uri.EscapeDataString(state)}", cookie: $"{SsoStateCookie.CookieName}={CookieValue(stateCookie)}"));
    }

    private static string Outcome(HttpResponseMessage r) => r.Headers.Location!.ToString();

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


    private async Task LinkMemberAsync()
    {
        _db.ChangeTracker.Clear();
        await _db.Set<AppUser>().Where(u => u.Id == _memberId).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExternalId, $"{_orgId:n}:sub-ada"));
    }

    private Task<HttpResponseMessage> EnforceAsync(bool enforced = true, Guid? caller = null, string? body = null) =>
        _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{_orgId}/idp/0", caller ?? _adminId, body: body ?? $$"""{"enforced":{{(enforced ? "true" : "false")}}}"""));

    /// <summary>Connects the IdP, links the member and turns enforcement on.</summary>
    private async Task EnforcedOrgAsync()
    {
        await SaveConfig();
        await LinkMemberAsync();
        Assert.Equal(HttpStatusCode.OK, (await EnforceAsync()).StatusCode);
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password = Password, string? cookie = null) =>
        _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/auth/login", cookie: cookie, body: JsonSerializer.Serialize(new { email, password })));

    private static async Task AssertEnforcedAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Null(CookieHeader(r, "wa.session"));
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        Assert.Equal("SSO_ENFORCED", json.RootElement.GetProperty("code").GetString());
        var err = Assert.Single(json.RootElement.GetProperty("errors").EnumerateArray());
        Assert.Equal("orgSlug", err.GetProperty("field").GetString());
        Assert.Equal("acme-sso", err.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Enforce_ThenMemberPasswordLogin_Is403SsoEnforced_WithOrgSlug_NoSessionCookie()
    {
        await EnforcedOrgAsync();

        await AssertEnforcedAsync(await LoginAsync("ada@contoso.com"));
    }

    [Fact]
    public async Task Enforce_WrongPassword_StillWrongPassword()
    {
        await EnforcedOrgAsync();

        var r = await LoginAsync("ada@contoso.com", "not-the-password-1");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Contains("WRONG_PASSWORD", await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Enforce_MemberSignupKnownEmail_Is403SsoEnforced()
    {
        await EnforcedOrgAsync();

        await AssertEnforcedAsync(await _client!.PostAsJsonAsync("/api/v1/auth/signup", new { email = "ada@contoso.com", password = Password }));
    }

    [Fact]
    public async Task Enforce_MemberMagicLinkRedeem_Is403SsoEnforced()
    {
        await EnforcedOrgAsync();
        var raw = await SeedMagicLinkAsync("ada@contoso.com");

        await AssertEnforcedAsync(await RedeemAsync(raw, null));
    }

    [Fact]
    public async Task Enforce_AdminPasswordLogin_Works()
    {
        await EnforcedOrgAsync();

        var r = await LoginAsync("sso-admin@x.com");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.NotNull(CookieHeader(r, "wa.session"));
    }

    [Fact]
    public async Task Enforce_OutsiderLogin_Works()
    {
        await EnforcedOrgAsync();

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync("outsider@x.com")).StatusCode);
    }

    [Fact]
    public async Task Enforce_ExistingSession_StillWorks()
    {
        var before = await LoginAsync("ada@contoso.com");
        var session = CookieValue(CookieHeader(before, "wa.session")!);
        await EnforcedOrgAsync();

        var me = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/auth/me", cookie: $"wa.session={session}"));

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Enforce_LinkCookieFirstLink_PasswordLoginLinks_AndReturnsSession()
    {
        await EnforcedOrgAsync();
        var first = await SignInAsync("sub-linker", "linker@contoso.com");
        var link = CookieValue(CookieHeader(first, SsoLinkCookie.CookieName)!);

        var login = await LoginAsync("linker@contoso.com", cookie: $"{SsoLinkCookie.CookieName}={link}");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.NotNull(CookieHeader(login, "wa.session"));
        using var json = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal("linked", json.RootElement.GetProperty("ssoLink").GetString());
        _db.ChangeTracker.Clear();
        Assert.Equal($"{_orgId:n}:sub-linker", (await _db.Set<AppUser>().SingleAsync(u => u.Id == _linkerId)).ExternalId);
        // Without the cookie another member is blocked.
        await AssertEnforcedAsync(await LoginAsync("grace@contoso.com"));
    }

    [Fact]
    public async Task Enforce_WithoutLinkedMember_Is400Validation()
    {
        await SaveConfig();

        var r = await EnforceAsync();

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Contains("VALIDATION", body, StringComparison.Ordinal);
        Assert.Contains("\"enforced\"", body, StringComparison.Ordinal);
        _db.ChangeTracker.Clear();
        Assert.False(await _db.Set<IdpConfig>().AnyAsync(i => i.OrganizationId == _orgId && i.Enforced));
    }

    [Fact]
    public async Task Enforce_WritesAuditRow_WithEnforcedTrue()
    {
        await EnforcedOrgAsync();
        Assert.Equal(HttpStatusCode.OK, (await EnforceAsync(false)).StatusCode);

        _db.ChangeTracker.Clear();
        var details = await _db.Set<OrgAuditEntry>().Where(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.SsoConfigChangedAction)
            .OrderBy(a => a.Id).Select(a => a.DetailsJson!).ToListAsync();
        Assert.Contains(details, d => d.Contains("\"change\":\"enforced\"", StringComparison.Ordinal) && d.Contains("\"enforced\":true", StringComparison.Ordinal));
        Assert.Contains(details, d => d.Contains("\"change\":\"unenforced\"", StringComparison.Ordinal) && d.Contains("\"enforced\":false", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Enforce_WithTenantId_Is400()
    {
        await SaveConfig();
        await LinkMemberAsync();

        var r = await EnforceAsync(body: $$"""{"enforced":true,"tenantId":"contoso.com","clientId":"{{ClientGuid}}"}""");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("\"enforced\"", await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Enforce_NoConfig_Is404()
    {
        await LinkMemberAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await EnforceAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await EnforceAsync(false)).StatusCode);
    }

    [Fact]
    public async Task Enforce_ByMember_Is403Forbidden()
    {
        await SaveConfig();
        await LinkMemberAsync();

        var r = await EnforceAsync(caller: _memberId);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("FORBIDDEN", await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Remove_ClearsEnforcement_SingleTransaction_AuditHasEnforced()
    {
        await EnforcedOrgAsync();
        await AssertEnforcedAsync(await LoginAsync("ada@contoso.com"));

        var del = await _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/idp/0", _adminId));

        Assert.True(del.IsSuccessStatusCode);
        var get = await _client.SendAsync(Req(HttpMethod.Get, $"/api/v1/orgs/{_orgId}/idp", _adminId));
        using var json = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        Assert.Empty(json.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync("ada@contoso.com")).StatusCode);
        _db.ChangeTracker.Clear();
        var removed = await _db.Set<OrgAuditEntry>().Where(a => a.OrganizationId == _orgId && a.DetailsJson!.Contains("\"change\":\"removed\"")).Select(a => a.DetailsJson!).SingleAsync();
        Assert.Contains("\"enforced\":true", removed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_ReturnsUnlinkedMembers()
    {
        await SaveConfig();
        await LinkMemberAsync(); // ada linked; linker + grace unlinked; admin excluded

        var get = await _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/orgs/{_orgId}/idp", _adminId));

        using var json = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        Assert.Equal(2, json.RootElement.GetProperty("unlinkedMembers").GetInt32());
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
            builder.UseSetting("Wa:Flags:TtlSeconds", "0"); // US-038-04: no cache window, so a toggle is seen at once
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
