using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Azurite;
using wa.application.Ports;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>US-043-02: edit workspace (#69) over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class WorkspaceUpdateEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _adminId;
    private Guid _memberId;
    private Guid _outsiderId;
    private Guid _orgId;
    private Guid _generalId;

    public async Task InitializeAsync()
    {
        _azurite = new SharedAzurite();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}").ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");

        _sql = new SharedMsSql();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        _adminId = await SeedUserAsync("wsu-admin@x.com");
        _memberId = await SeedUserAsync("wsu-member@x.com");
        _outsiderId = await SeedUserAsync("wsu-outsider@x.com");
        _orgId = await SeedOrgAsync();
        _generalId = await SeedWorkspaceAsync(_orgId, Workspace.GeneralName);

        _factory = new TestFactory();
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

    private async Task<Guid> SeedOrgAsync()
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-wsu", Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        _db.Set<OrgMember>().AddRange(
            new OrgMember { OrganizationId = org.Id, AppUserId = _adminId, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow },
            new OrgMember { OrganizationId = org.Id, AppUserId = _memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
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

    private async Task<Guid> SeedWorkspaceAsync(Guid orgId, string name, byte status = Workspace.ActiveStatus)
    {
        var planId = await _db.Set<Organization>().Where(o => o.Id == orgId).Select(o => o.PlanId).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<Workspace>().Add(new Workspace { Id = id, OrganizationId = orgId, Name = name, PlanId = planId, Status = status, CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private const string StorageBody = """{"limitsOverrides":{"storageQuota":123456789}}""";

    private Task<HttpResponseMessage> Patch(Guid? caller, Guid wsId, string body, Guid? orgId = null) =>
        _client!.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{orgId ?? _orgId}/workspaces/{wsId}", caller, body));

    private Task<HttpResponseMessage> List(Guid? caller) => _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/orgs/{_orgId}/workspaces", caller));

    private async Task<List<JsonElement>> Items()
    {
        var response = await List(_adminId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonOf(response)).GetProperty("items").EnumerateArray().ToList();
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private Task<Workspace> Row(Guid wsId) => _db.Set<Workspace>().AsNoTracking().SingleAsync(w => w.Id == wsId);

    private Task<List<OrgAuditEntry>> UpdatedAudits() =>
        _db.Set<OrgAuditEntry>().AsNoTracking().Where(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.WorkspaceUpdatedAction).OrderBy(a => a.Id).ToListAsync();

    private async Task<Guid> PlanId(string code) => await _db.Set<Plan>().Where(p => p.Code == code).Select(p => p.Id).SingleAsync();

    private static string[] Changed(OrgAuditEntry audit) =>
        JsonDocument.Parse(audit.DetailsJson!).RootElement.GetProperty("changed").EnumerateArray().Select(e => e.GetString()!).ToArray();

    [Fact]
    public async Task Patch_ThenList_ShowsSavedOverrides()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        var response = await Patch(_adminId, marketing, StorageBody);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await Items()).ToDictionary(i => i.GetProperty("name").GetString()!);
        Assert.Equal(123456789, items["Marketing"].GetProperty("limitsOverrides").GetProperty("storageQuota").GetInt64());
        Assert.Empty(items["General"].GetProperty("limitsOverrides").EnumerateObject());
        Assert.Single(await UpdatedAudits());
    }

    [Fact]
    public async Task StorageOverride_AppliesToThatWorkspaceOnly_Audited()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");
        var before = (await Items()).ToDictionary(i => i.GetProperty("name").GetString()!);
        var generalAllowed = before["General"].GetProperty("storageAllowedBytes").GetInt64();

        var response = await Patch(_adminId, marketing, StorageBody);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(123456789, body.GetProperty("limitsOverrides").GetProperty("storageQuota").GetInt64());
        Assert.Equal("""{"storageQuota":123456789}""", (await Row(marketing)).LimitsOverrides);
        var after = (await Items()).ToDictionary(i => i.GetProperty("name").GetString()!);
        Assert.Equal(123456789, after["Marketing"].GetProperty("storageAllowedBytes").GetInt64());
        Assert.Equal(generalAllowed, after["General"].GetProperty("storageAllowedBytes").GetInt64());

        var audit = Assert.Single(await UpdatedAudits());
        Assert.Equal(OrgAuditEntry.WorkspaceEntityType, audit.EntityType);
        Assert.Equal(marketing, audit.EntityId);
        Assert.Equal(_adminId, audit.ActorAppUserId);
        Assert.Equal(["limits"], Changed(audit));
        var details = JsonDocument.Parse(audit.DetailsJson!).RootElement;
        var storage = details.GetProperty("limits").GetProperty("storageQuota");
        Assert.Equal(JsonValueKind.Null, storage.GetProperty("from").ValueKind);
        Assert.Equal(123456789, storage.GetProperty("to").GetInt64());
        Assert.False(details.TryGetProperty("plan", out _));
    }

    [Fact]
    public async Task PlanChange_StoresPlan_AuditsPlanDiff()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        var response = await Patch(_adminId, marketing, """{"plan":"free"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("free", (await JsonOf(response)).GetProperty("plan").GetString());
        Assert.Equal(await PlanId("free"), (await Row(marketing)).PlanId);
        var audit = Assert.Single(await UpdatedAudits());
        var plan = JsonDocument.Parse(audit.DetailsJson!).RootElement.GetProperty("plan");
        Assert.Equal("business", plan.GetProperty("from").GetString());
        Assert.Equal("free", plan.GetProperty("to").GetString());
    }

    [Theory]
    [InlineData("""{"name":"Renamed","plan":"free","limitsOverrides":{"diskSpace":5}}""")]
    [InlineData("""{"name":"Renamed","plan":"free","limitsOverrides":{"storageQuota":-1}}""")]
    [InlineData("""{"name":"Renamed","plan":"free","limitsOverrides":{"storageQuota":"5"}}""")]
    [InlineData("""{"name":"Renamed","plan":"free","limitsOverrides":[1]}""")]
    public async Task BadOverride_400Validation_NothingChanges(string json)
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");
        var planBefore = (await Row(marketing)).PlanId;

        var response = await Patch(_adminId, marketing, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("limitsOverrides", body.GetProperty("errors")[0].GetProperty("field").GetString());
        var row = await Row(marketing);
        Assert.Equal("Marketing", row.Name);
        Assert.Equal(planBefore, row.PlanId);
        Assert.Null(row.LimitsOverrides);
        Assert.Empty(await UpdatedAudits());
    }

    [Fact]
    public async Task UnknownPlan_400_NothingChanges()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        var response = await Patch(_adminId, marketing, """{"plan":"nope"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("plan", (await JsonOf(response)).GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Empty(await UpdatedAudits());
    }

    [Fact]
    public async Task NoCookie401_Member403_Outsider404_NothingChanges()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Patch(null, marketing, StorageBody)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Patch(_memberId, marketing, StorageBody)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Patch(_outsiderId, marketing, StorageBody)).StatusCode);
        Assert.Null((await Row(marketing)).LimitsOverrides);
        Assert.Empty(await UpdatedAudits());
    }

    [Fact]
    public async Task General_Rename_400_NameKept()
    {
        var response = await Patch(_adminId, _generalId, """{"name":"HQ"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("name", (await JsonOf(response)).GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(Workspace.GeneralName, (await Row(_generalId)).Name);

        var ok = await Patch(_adminId, _generalId, """{"name":"General","status":"archived","limitsOverrides":{"retentionDays":3}}""");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var row = await Row(_generalId);
        Assert.Equal(Workspace.ActiveStatus, row.Status);
        Assert.Equal("""{"retentionDays":3}""", row.LimitsOverrides);
    }

    [Fact]
    public async Task Rename_ToTakenOrGeneral_409()
    {
        await SeedWorkspaceAsync(_orgId, "Marketing");
        var sales = await SeedWorkspaceAsync(_orgId, "Sales");

        var taken = await Patch(_adminId, sales, """{"name":"Marketing"}""");
        var general = await Patch(_adminId, sales, """{"name":"general"}""");

        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        var takenBody = await JsonOf(taken);
        Assert.Equal("WORKSPACE_NAME_TAKEN", takenBody.GetProperty("code").GetString());
        Assert.Equal("Marketing", takenBody.GetProperty("errors")[0].GetProperty("message").GetString());
        Assert.Equal(HttpStatusCode.Conflict, general.StatusCode);
        Assert.Equal("General", (await JsonOf(general)).GetProperty("errors")[0].GetProperty("message").GetString());
        Assert.Equal("Sales", (await Row(sales)).Name);
        Assert.Empty(await UpdatedAudits());
    }

    [Fact]
    public async Task Rename_200_AuditHasNoNameText()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        var response = await Patch(_adminId, marketing, """{"name":"Brand"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Brand", (await Row(marketing)).Name);
        var audit = Assert.Single(await UpdatedAudits());
        Assert.Equal(["name"], Changed(audit));
        Assert.DoesNotContain("Marketing", audit.DetailsJson!);
        Assert.DoesNotContain("Brand", audit.DetailsJson!);
    }

    [Fact]
    public async Task SameValues_200_NoAudit()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        Assert.Equal(HttpStatusCode.OK, (await Patch(_adminId, marketing, StorageBody)).StatusCode);
        var again = await Patch(_adminId, marketing, StorageBody);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(123456789, (await JsonOf(again)).GetProperty("limitsOverrides").GetProperty("storageQuota").GetInt64());
        Assert.Single(await UpdatedAudits());
    }

    [Fact]
    public async Task NullOverrides_ClearsColumn()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");
        await Patch(_adminId, marketing, StorageBody);

        var response = await Patch(_adminId, marketing, """{"limitsOverrides":null}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await JsonOf(response)).GetProperty("limitsOverrides").EnumerateObject());
        Assert.Null((await Row(marketing)).LimitsOverrides);
        var audits = await UpdatedAudits();
        Assert.Equal(2, audits.Count);
        var storage = JsonDocument.Parse(audits[1].DetailsJson!).RootElement.GetProperty("limits").GetProperty("storageQuota");
        Assert.Equal(123456789, storage.GetProperty("from").GetInt64());
        Assert.Equal(JsonValueKind.Null, storage.GetProperty("to").ValueKind);
    }

    [Fact]
    public async Task UnknownOrOtherOrg_404()
    {
        var planId = await _db.Set<Organization>().Where(o => o.Id == _orgId).Select(o => o.PlanId).SingleAsync();
        var other = new Organization { Id = Guid.NewGuid(), Slug = "other-update", Name = "Other", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(other);
        await _db.SaveChangesAsync();
        var foreign = await SeedWorkspaceAsync(other.Id, "Foreign");

        Assert.Equal(HttpStatusCode.NotFound, (await Patch(_adminId, Guid.NewGuid(), StorageBody)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Patch(_adminId, foreign, StorageBody)).StatusCode);
        Assert.Null((await Row(foreign)).LimitsOverrides);
    }


    private sealed class TestFactory : WebApplicationFactory<Program>
    {
        public RecordingPublisher Publisher { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(Publisher);
            });
        }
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
}
