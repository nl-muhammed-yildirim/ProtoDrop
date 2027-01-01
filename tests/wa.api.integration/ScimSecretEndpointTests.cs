using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Azurite;
using wa.application.UseCases.Organizations;
using wa.domain;
using wa.domain.Scim;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>T-039-03: generate, rotate and revoke the SCIM secret (TA-4.2 #49, #73 scim object) over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class ScimSecretEndpointTests : IAsyncLifetime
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

        _adminId = await SeedUserAsync("scim-admin@x.com");
        _memberId = await SeedUserAsync("scim-member@x.com");
        _otherAdminId = await SeedUserAsync("scim-other@x.com");
        _orgId = await SeedOrgAsync("acme-scim", _adminId, _memberId);
        await SeedOrgAsync("other-scim", _otherAdminId, null);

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

    private Task<HttpResponseMessage> Post(Guid? caller, Guid? org = null) => _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{org ?? _orgId}/scim/secret", caller));

    private Task<HttpResponseMessage> Del(Guid? caller, string query = "") => _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/scim/secret{query}", caller));

    private Task<HttpResponseMessage> Get(Guid? caller) => _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/orgs/{_orgId}/idp", caller));

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<JsonElement> ScimOf(Guid caller) => (await JsonOf(await Get(caller))).GetProperty("scim");

    private async Task<Organization> Org()
    {
        await using var db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(_sql.GetConnectionString()).Options);
        return await db.Set<Organization>().AsNoTracking().FirstAsync(o => o.Id == _orgId);
    }

    private Task<List<OrgAuditEntry>> Audits() =>
        _db.Set<OrgAuditEntry>().AsNoTracking().Where(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.ScimSecretChangedAction).OrderBy(a => a.Id).ToListAsync();

    [Fact]
    public async Task Post_Generates_SecretMatchesFormat_StoresOnlyHash_AndGetShowsActive()
    {
        var response = await Post(_adminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await JsonOf(response);
        var secret = json.GetProperty("secret").GetString()!;
        Assert.Matches("^scim_[0-9a-f]{64}$", secret);
        var org = await Org();
        Assert.Equal(32, org.ScimSecretHash!.Length);
        Assert.NotEqual(Encoding.UTF8.GetBytes(secret).Take(32), org.ScimSecretHash);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(secret)), org.ScimSecretHash);
        Assert.Null(org.ScimPreviousSecretHash);
        var scim = await ScimOf(_adminId);
        Assert.True(scim.GetProperty("active").GetBoolean());
        Assert.Equal(JsonValueKind.Null, scim.GetProperty("previousExpiresAt").ValueKind);
        Assert.Equal("https://api.example.test/scim/acme-scim", scim.GetProperty("baseUrl").GetString());
        var audit = Assert.Single(await Audits());
        Assert.Equal(OrgAuditEntry.OrganizationEntityType, audit.EntityType);
        Assert.Equal(_adminId, audit.ActorAppUserId);
        Assert.Contains("generated", audit.DetailsJson);
        Assert.DoesNotContain(secret, audit.DetailsJson);
        Assert.DoesNotContain(Convert.ToHexStringLower(org.ScimSecretHash), audit.DetailsJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secret, await (await Get(_adminId)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SecondPost_Rotates_SetsPreviousExpiry_RevokePrevious_Then404()
    {
        await Post(_adminId);
        var first = await Org();
        var second = await Post(_adminId);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var org = await Org();
        Assert.Equal(first.ScimSecretHash, org.ScimPreviousSecretHash);
        Assert.NotEqual(first.ScimSecretHash, org.ScimSecretHash);
        Assert.NotNull(org.ScimPreviousSecretExpiresAtUtc);
        Assert.Equal(JsonValueKind.String, (await ScimOf(_adminId)).GetProperty("previousExpiresAt").ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, (await Del(_adminId, "?scope=previous")).StatusCode);
        var after = await Org();
        Assert.Null(after.ScimPreviousSecretHash);
        Assert.Equal(org.ScimSecretHash, after.ScimSecretHash);
        Assert.Equal(HttpStatusCode.NotFound, (await Del(_adminId, "?scope=previous")).StatusCode);
        Assert.Equal(new[] { "generated", "rotated", "previous_revoked" }, (await Audits()).Select(a => JsonDocument.Parse(a.DetailsJson!).RootElement.GetProperty("change").GetString()!).ToArray());
    }

    [Fact]
    public async Task Delete_RevokesAll_GetShowsInactive_ThenNothingToRevoke404()
    {
        await Post(_adminId);

        Assert.Equal(HttpStatusCode.NoContent, (await Del(_adminId)).StatusCode);
        var org = await Org();
        Assert.Null(org.ScimSecretHash);
        Assert.Null(org.ScimPreviousSecretHash);
        Assert.False((await ScimOf(_adminId)).GetProperty("active").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await Del(_adminId)).StatusCode);
    }

    [Fact]
    public async Task Store_MarkSynced_ListsAge_OnlyForActiveSecret_AndRegenerateClearsSyncAndRejectedTimes()
    {
        var store = _factory!.Services.GetRequiredService<IScimSecretStore>();
        var now = new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc);
        await store.MarkSyncedAsync(_orgId, now, CancellationToken.None);
        Assert.Empty(await store.ListSyncAgesAsync(CancellationToken.None)); // synced but no secret
        await Post(_adminId);
        Assert.Null((await Org()).ScimLastSyncAtUtc);

        await store.MarkSyncedAsync(_orgId, now, CancellationToken.None);
        await store.MarkRejectedAsync(_orgId, now, CancellationToken.None);

        var age = Assert.Single(await store.ListSyncAgesAsync(CancellationToken.None));
        Assert.Equal("acme-scim", age.OrgSlug);
        Assert.Equal(now.Ticks, age.LastSyncAtUtc.Ticks);
        await Post(_adminId); // a rotation keeps the history
        Assert.NotNull((await Org()).ScimLastSyncAtUtc);
        Assert.NotNull((await Org()).ScimLastRejectedAtUtc);

        Assert.Equal(HttpStatusCode.NoContent, (await Del(_adminId)).StatusCode);
        Assert.Empty(await store.ListSyncAgesAsync(CancellationToken.None));
        await Post(_adminId);

        var org = await Org();
        Assert.Null(org.ScimLastSyncAtUtc);
        Assert.Null(org.ScimLastRejectedAtUtc);
        Assert.Empty(await store.ListSyncAgesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Status_ProvisionedUsers_CountsOnlyActiveResourcesWithAnAccount() // US-039-01
    {
        await Post(_adminId);
        Assert.Equal(0, (await ScimOf(_adminId)).GetProperty("provisionedUsers").GetInt32());
        _db.Set<ScimUser>().AddRange(
            new ScimUser { Id = Guid.NewGuid(), OrganizationId = _orgId, UserName = "a@x.com", Active = true, AppUserId = _memberId, Ownership = ScimOwnership.Created, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow },
            new ScimUser { Id = Guid.NewGuid(), OrganizationId = _orgId, UserName = "b@x.com", Active = false, AppUserId = _adminId, Ownership = ScimOwnership.Created, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow },
            new ScimUser { Id = Guid.NewGuid(), OrganizationId = _orgId, UserName = "c@x.com", Active = true, AppUserId = null, Ownership = ScimOwnership.Pending, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        Assert.Equal(1, (await ScimOf(_adminId)).GetProperty("provisionedUsers").GetInt32());
    }

    [Fact]
    public async Task Auth_NoSession401_Member403_Outsider404()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(_memberId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(_otherAdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Del(null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Del(_memberId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Del(_otherAdminId)).StatusCode);
        Assert.Null((await Org()).ScimSecretHash);
    }

    [Fact]
    public async Task Delete_UnknownScope_Is400_OnField_scope()
    {
        await Post(_adminId);

        var response = await Del(_adminId, "?scope=x");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("scope", await response.Content.ReadAsStringAsync());
        Assert.NotNull((await Org()).ScimSecretHash);
    }
}
