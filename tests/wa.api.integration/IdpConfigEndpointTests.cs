using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Testcontainers.Azurite;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>T-038-01: save, read and remove the Entra configuration (TA-4.2 #46, #73) over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class IdpConfigEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";
    private const string ClientGuid = "ABCDEF01-2345-6789-ABCD-EF0123456789";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;
    private Guid _adminId;
    private Guid _memberId;
    private Guid _otherAdminId;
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

        _adminId = await SeedUserAsync("idp-admin@x.com");
        _memberId = await SeedUserAsync("idp-member@x.com");
        _otherAdminId = await SeedUserAsync("idp-other@x.com");
        _orgId = await SeedOrgAsync("acme-idp", _adminId, _memberId);
        await SeedOrgAsync("other-idp", _otherAdminId, null);

        _factory = new WebApplicationFactory<Program>();
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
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

    private async Task<Guid> SeedOrgAsync(string slug, Guid admin, Guid? member)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var org = new Organization { Id = Guid.NewGuid(), Slug = slug, Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = org.Id, AppUserId = admin, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow });
        if (member is { } m) _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = org.Id, AppUserId = m, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return org.Id;
    }

    private static string Cookie(Guid id)
    {
        // Forged wa.session cookie - same idiom as OrganizationEndpointTests.Post.
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private static HttpRequestMessage Req(HttpMethod method, string url, Guid? userId, string? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (userId is { } id) request.Headers.Add("Cookie", Cookie(id));
        return request;
    }

    private Task<HttpResponseMessage> Save(Guid? caller, string body, string provider = "0") =>
        _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{_orgId}/idp/{provider}", caller, body));

    private Task<HttpResponseMessage> Get(Guid? caller) => _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/orgs/{_orgId}/idp", caller));

    private Task<HttpResponseMessage> Delete(Guid? caller) => _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/idp/0", caller));

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static string Body(string tenant = "contoso.com", string client = ClientGuid) => $$"""{"tenantId":"{{tenant}}","clientId":"{{client}}"}""";

    private Task<List<IdpConfig>> Rows() => _db.Set<IdpConfig>().AsNoTracking().Where(i => i.OrganizationId == _orgId).ToListAsync();

    private Task<List<OrgAuditEntry>> Audits() =>
        _db.Set<OrgAuditEntry>().AsNoTracking().Where(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.SsoConfigChangedAction).OrderBy(a => a.Id).ToListAsync();

    [Fact]
    public async Task Save_InsertsRow_NormalizesTenant_WritesOneAuditRow()
    {
        var response = await Save(_adminId, Body("Admin@Contoso.com"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal(0, json.GetProperty("provider").GetInt32());
        Assert.Equal("contoso.com", json.GetProperty("tenantId").GetString());
        Assert.False(json.GetProperty("enforced").GetBoolean());
        var row = Assert.Single(await Rows());
        Assert.Equal(IdpProvider.EntraOidc, row.Provider);
        Assert.False(row.Enforced);
        Assert.Equal("contoso.com", row.TenantId);
        Assert.Equal(ClientGuid.ToLowerInvariant(), row.ClientId);
        Assert.Null(row.Issuer);
        var audit = Assert.Single(await Audits());
        Assert.Equal(OrgAuditEntry.IdpConfigEntityType, audit.EntityType);
        Assert.Equal(row.Id, audit.EntityId);
        Assert.Equal(_adminId, audit.ActorAppUserId);
        Assert.Equal("connected", JsonDocument.Parse(audit.DetailsJson!).RootElement.GetProperty("change").GetString());
    }

    [Fact]
    public async Task SaveRequiredGroup_Trims_Stores_AuditHasRequiredGroup_GetReturnsIt()
    {
        await Save(_adminId, Body());

        var response = await Save(_adminId, """{"requiredGroup":"  ProtoDrop-Users "}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ProtoDrop-Users", (await JsonOf(response)).GetProperty("requiredGroup").GetString());
        Assert.Equal("ProtoDrop-Users", Assert.Single(await Rows()).RequiredGroup);
        var audits = await Audits();
        var details = JsonDocument.Parse(audits[^1].DetailsJson!).RootElement;
        Assert.Equal("group_set", details.GetProperty("change").GetString());
        Assert.Equal("ProtoDrop-Users", details.GetProperty("requiredGroup").GetString());
        var item = Assert.Single((await JsonOf(await Get(_adminId))).GetProperty("items").EnumerateArray());
        Assert.Equal("ProtoDrop-Users", item.GetProperty("requiredGroup").GetString());
    }

    [Fact]
    public async Task SaveRequiredGroup_Empty_ClearsToNull_AuditGroupCleared()
    {
        await Save(_adminId, Body());
        await Save(_adminId, """{"requiredGroup":"g"}""");

        var response = await Save(_adminId, """{"requiredGroup":""}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await JsonOf(response)).GetProperty("requiredGroup").ValueKind);
        Assert.Null(Assert.Single(await Rows()).RequiredGroup);
        Assert.Equal("group_cleared", JsonDocument.Parse((await Audits())[^1].DetailsJson!).RootElement.GetProperty("change").GetString());
    }

    [Fact]
    public async Task SaveRequiredGroup_WithTenantId_Is400_OnRequiredGroupField()
    {
        await Save(_adminId, Body());

        var response = await Save(_adminId, """{"tenantId":"contoso.com","requiredGroup":"g"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("requiredGroup", (await JsonOf(response)).GetProperty("errors")[0].GetProperty("field").GetString());
    }

    [Fact]
    public async Task SaveRequiredGroup_NonAscii_Is400()
    {
        await Save(_adminId, Body());

        var response = await Save(_adminId, """{"requiredGroup":"Gruppé"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(Assert.Single(await Rows()).RequiredGroup);
    }

    [Fact]
    public async Task SaveRequiredGroup_PlainMember_403()
    {
        await Save(_adminId, Body());

        Assert.Equal(HttpStatusCode.Forbidden, (await Save(_memberId, """{"requiredGroup":"g"}""")).StatusCode);
    }

    [Fact]
    public async Task SaveRequiredGroup_NoConfig_404() =>
        Assert.Equal(HttpStatusCode.NotFound, (await Save(_adminId, """{"requiredGroup":"g"}""")).StatusCode);

    [Fact]
    public async Task SecondSave_UpdatesSameRow_KeepsCreatedAt_TwoAuditRows()
    {
        await Save(_adminId, Body());
        var first = Assert.Single(await Rows());

        Assert.Equal(HttpStatusCode.OK, (await Save(_adminId, Body("fabrikam.com"))).StatusCode);

        var row = Assert.Single(await Rows());
        Assert.Equal(first.Id, row.Id);
        Assert.Equal("fabrikam.com", row.TenantId);
        Assert.Equal(first.CreatedAtUtc, row.CreatedAtUtc);
        var audits = await Audits();
        Assert.Equal(2, audits.Count);
        Assert.Equal("updated", JsonDocument.Parse(audits[1].DetailsJson!).RootElement.GetProperty("change").GetString());
    }

    [Fact]
    public async Task Get_Admin_ListsConfig_WithRedirectUri_AndNoSecret()
    {
        await Save(_adminId, Body());

        var response = await Get(_adminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal("https://api.example.test/api/v1/auth/sso/oidc/acme-idp/callback", json.GetProperty("redirectUri").GetString());
        var item = Assert.Single(json.GetProperty("items").EnumerateArray());
        Assert.Equal("contoso.com", item.GetProperty("tenantId").GetString());
        Assert.Equal(ClientGuid.ToLowerInvariant(), item.GetProperty("clientId").GetString());
        Assert.DoesNotContain("secret", (await response.Content.ReadAsStringAsync()), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Get_PlainMember_403()
    {
        var response = await Get(_memberId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("FORBIDDEN", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Get_AdminOfAnotherOrg_404()
    {
        var response = await Get(_otherAdminId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Get_NoSession_401() => Assert.Equal(HttpStatusCode.Unauthorized, (await Get(null)).StatusCode);

    [Fact]
    public async Task Save_PlainMember_403_NoRow()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Save(_memberId, Body())).StatusCode);

        Assert.Empty(await Rows());
        Assert.Empty(await Audits());
    }

    [Fact]
    public async Task Save_NoSession_401() => Assert.Equal(HttpStatusCode.Unauthorized, (await Save(null, Body())).StatusCode);

    [Fact]
    public async Task Save_ProviderSaml_400_OnProviderField()
    {
        var response = await Save(_adminId, Body(), provider: "1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal("VALIDATION", json.GetProperty("code").GetString());
        Assert.Equal("provider", json.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Empty(await Rows());
    }

    [Theory]
    [InlineData("common", ClientGuid, "tenantId")]
    [InlineData("contoso.com", "not-a-guid", "clientId")]
    public async Task Save_BadIdentifier_400_OnField(string tenant, string client, string field)
    {
        var response = await Save(_adminId, Body(tenant, client));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(field, (await JsonOf(response)).GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Empty(await Rows());
        Assert.Empty(await Audits());
    }

    [Fact]
    public async Task Delete_RemovesRow_WritesAudit_ThenSecondDelete404()
    {
        await Save(_adminId, Body());

        Assert.Equal(HttpStatusCode.NoContent, (await Delete(_adminId)).StatusCode);

        Assert.Empty(await Rows());
        var audits = await Audits();
        Assert.Equal(2, audits.Count);
        Assert.Equal("removed", JsonDocument.Parse(audits[1].DetailsJson!).RootElement.GetProperty("change").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(_adminId)).StatusCode);
    }
}
