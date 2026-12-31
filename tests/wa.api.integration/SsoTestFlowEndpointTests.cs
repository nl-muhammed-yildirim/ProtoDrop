using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Azurite;
using wa.application.unit.Sso;
using wa.application.UseCases.Sso;
using wa.domain;
using wa.infrastructure.Persistence;
using wa.infrastructure.Sso;

namespace wa.api.integration;

/// <summary>T-038-01: the Entra test sign-in (TA-4.2 #43, #44) over a real host and an in-process issuer. Fresh Azurite + SQL 2022 per fact.</summary>
public class SsoTestFlowEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";
    private const string ClientGuid = "abcdef01-2345-6789-abcd-ef0123456789";
    private const string ResultBase = "http://localhost:5173/org/sso-test?outcome=";

    private readonly FakeEntraIssuer _issuer = new();
    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _adminId;
    private Guid _memberId;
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
        _memberId = await SeedUserAsync("sso-member@x.com");
        _orgId = await SeedOrgAsync();

        _factory = new TestFactory(_issuer);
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

    private async Task<Guid> SeedUserAsync(string email)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Org User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedOrgAsync()
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-sso", Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        _db.Set<OrgMember>().AddRange(
            new OrgMember { OrganizationId = org.Id, AppUserId = _adminId, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow },
            new OrgMember { OrganizationId = org.Id, AppUserId = _memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return org.Id;
    }

    private static string SessionCookie(Guid id)
    {
        // Forged wa.session cookie - same idiom as OrganizationEndpointTests.Post.
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private static HttpRequestMessage Req(HttpMethod method, string url, Guid? userId, string? stateCookie = null, string? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        var cookies = new List<string>();
        if (userId is { } id) cookies.Add(SessionCookie(id));
        if (stateCookie is not null) cookies.Add($"{SsoStateCookie.CookieName}={stateCookie}");
        if (cookies.Count > 0) request.Headers.Add("Cookie", string.Join("; ", cookies));
        return request;
    }

    private Task<HttpResponseMessage> SaveConfig(string tenant = "contoso.com") =>
        _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{_orgId}/idp/0", _adminId, body: $$"""{"tenantId":"{{tenant}}","clientId":"{{ClientGuid}}"}"""));

    private Task<HttpResponseMessage> Start(Guid? caller, string mode = "test") =>
        _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/auth/sso/oidc/acme-sso/start?mode={mode}", caller));

    private Task<HttpResponseMessage> Callback(Guid? caller, string? stateCookie, string query) =>
        _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/auth/sso/oidc/acme-sso/callback?{query}", caller, stateCookie));

    private static string QueryValue(Uri url, string key) =>
        Uri.UnescapeDataString(url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).First(p => p[0] == key)[1]);

    private static string? SetCookieOf(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Set-Cookie", out var values) ? values.FirstOrDefault(v => v.StartsWith(SsoStateCookie.CookieName + "=", StringComparison.Ordinal)) : null;

    /// <summary>Saves the config and runs the start route; returns the authorize URL, the state cookie value and the Set-Cookie header.</summary>
    private async Task<(Uri Authorize, string Cookie, string SetCookie)> StartFlow()
    {
        Assert.Equal(HttpStatusCode.OK, (await SaveConfig()).StatusCode);
        var response = await Start(_adminId);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var setCookie = SetCookieOf(response)!;
        Assert.NotNull(setCookie);
        var value = setCookie[(SsoStateCookie.CookieName.Length + 1)..setCookie.IndexOf(';', StringComparison.Ordinal)];
        return (response.Headers.Location!, value, setCookie);
    }

    private void RegisterCode(Uri authorize, string code, string audience = ClientGuid) =>
        _issuer.RegisterCode(code, QueryValue(authorize, "nonce"), QueryValue(authorize, "code_challenge"), audience);

    [Fact]
    public async Task SavedConfig_IsWhatSignInUses()
    {
        var (authorize, cookie, setCookie) = await StartFlow();

        Assert.StartsWith("https://login.microsoftonline.com/contoso.com/oauth2/v2.0/authorize?", authorize.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal(ClientGuid, QueryValue(authorize, "client_id"));
        Assert.Equal("https://api.example.test/api/v1/auth/sso/oidc/acme-sso/callback", QueryValue(authorize, "redirect_uri"));
        Assert.Equal("S256", QueryValue(authorize, "code_challenge_method"));
        // D9 cookie settings.
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth/sso/oidc/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=600", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", setCookie, StringComparison.OrdinalIgnoreCase);
        RegisterCode(authorize, "code-ok");

        var callback = await Callback(_adminId, cookie, $"code=code-ok&state={Uri.EscapeDataString(QueryValue(authorize, "state"))}");

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal(ResultBase + "ok", callback.Headers.Location!.ToString());
        var cleared = SetCookieOf(callback)!;
        Assert.NotNull(cleared);
        Assert.Contains("expires=Thu, 01 Jan 1970", cleared, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth/sso/oidc/", cleared, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TokenForAnotherClient_IsBadToken() // EC-038-2
    {
        var (authorize, cookie, _) = await StartFlow();
        RegisterCode(authorize, "code-other", audience: "99999999-9999-9999-9999-999999999999");

        var callback = await Callback(_adminId, cookie, $"code=code-other&state={Uri.EscapeDataString(QueryValue(authorize, "state"))}");

        Assert.Equal(ResultBase + "bad_token", callback.Headers.Location!.ToString());
    }

    [Fact]
    public async Task ReplayedCallback_WithoutCookie_IsStateMismatch() // EC-038-6
    {
        var (authorize, cookie, _) = await StartFlow();
        RegisterCode(authorize, "code-replay");
        var query = $"code=code-replay&state={Uri.EscapeDataString(QueryValue(authorize, "state"))}";
        Assert.Equal(ResultBase + "ok", (await Callback(_adminId, cookie, query)).Headers.Location!.ToString());

        var replay = await Callback(_adminId, null, query); // the browser dropped the cleared cookie

        Assert.Equal(ResultBase + "state_mismatch", replay.Headers.Location!.ToString());
    }

    [Fact]
    public async Task TamperedState_IsStateMismatch()
    {
        var (authorize, cookie, _) = await StartFlow();
        RegisterCode(authorize, "code-state");

        var callback = await Callback(_adminId, cookie, "code=code-state&state=tampered");

        Assert.Equal(ResultBase + "state_mismatch", callback.Headers.Location!.ToString());
    }

    [Fact]
    public async Task ModeMember_404()
    {
        await SaveConfig();

        Assert.Equal(HttpStatusCode.NotFound, (await Start(_adminId, "member")).StatusCode);
    }

    [Fact]
    public async Task Start_PlainMember_403_NoSession_401_NoConfig_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Start(_adminId)).StatusCode); // no config yet
        await SaveConfig();

        Assert.Equal(HttpStatusCode.Forbidden, (await Start(_memberId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Start(null)).StatusCode);
    }

    [Fact]
    public async Task IssuerFailure_IsUpstream()
    {
        var (authorize, cookie, _) = await StartFlow();
        RegisterCode(authorize, "code-5xx");
        _issuer.FailWith5xx = true;

        var callback = await Callback(_adminId, cookie, $"code=code-5xx&state={Uri.EscapeDataString(QueryValue(authorize, "state"))}");

        Assert.Equal(ResultBase + "upstream", callback.Headers.Location!.ToString());
    }

    private sealed class TestFactory(FakeEntraIssuer issuer) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEntraOidcClient>();
                services.AddSingleton<IEntraOidcClient>(new EntraOidcClient(new HttpClient(issuer, disposeHandler: false)));
            });
        }
    }
}
