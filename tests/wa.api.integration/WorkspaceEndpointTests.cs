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

/// <summary>US-043-01: create (#67) and list (#68) workspaces over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class WorkspaceEndpointTests : IAsyncLifetime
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

        _adminId = await SeedUserAsync("ws-admin@x.com");
        _memberId = await SeedUserAsync("ws-member@x.com");
        _outsiderId = await SeedUserAsync("ws-outsider@x.com");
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
        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-ws", Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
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

    private async Task SeedActiveTransferAsync(Guid workspaceId, long sizeBytes)
    {
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = $"transfers/{Guid.NewGuid():N}/f", SizeBytes = sizeBytes, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
        var transfer = new Transfer
        {
            Id = Guid.NewGuid(),
            LinkId = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Status = 1,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(10),
            MaxDownloads = 5,
            SenderName = "Member",
            OwnerAppUserId = _memberId,
            WorkspaceId = workspaceId,
            TotalBytes = sizeBytes,
            FileCount = 1,
            CreatedAtUtc = DateTime.UtcNow
        };
        _db.Set<BlobRef>().Add(blob);
        _db.Set<Transfer>().Add(transfer);
        await _db.SaveChangesAsync();
        _db.Set<FileItem>().Add(new FileItem { Id = Guid.NewGuid(), TransferId = transfer.Id, BlobRefId = blob.Id, OriginalName = "f.bin", SizeBytes = sizeBytes, SortOrder = 0 });
        await _db.SaveChangesAsync();
    }

    private Task<HttpResponseMessage> Create(Guid? caller, string? name, Guid? orgId = null, string? description = null) =>
        _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{orgId ?? _orgId}/workspaces", caller, JsonSerializer.Serialize(new { name, description })));

    private Task<HttpResponseMessage> List(Guid? caller) => _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/orgs/{_orgId}/workspaces", caller));

    private async Task<List<JsonElement>> Items()
    {
        var response = await List(_adminId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonOf(response)).GetProperty("items").EnumerateArray().ToList();
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private Task<int> WorkspaceCount(Guid orgId) => _db.Set<Workspace>().AsNoTracking().CountAsync(w => w.OrganizationId == orgId);

    private Task<int> CreatedAuditCount() =>
        _db.Set<OrgAuditEntry>().AsNoTracking().CountAsync(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.WorkspaceCreatedAction);

    private static async Task AssertNameTaken(HttpResponseMessage response, string existingName)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("WORKSPACE_NAME_TAKEN", body.GetProperty("code").GetString());
        var error = body.GetProperty("errors")[0];
        Assert.Equal("name", error.GetProperty("field").GetString());
        Assert.Equal(existingName, error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Create_Is201_RowOnOrgPlan_AuditedOnce()
    {
        var response = await Create(_adminId, "  Marketing ", description: "Campaigns");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("Marketing", body.GetProperty("name").GetString());
        Assert.Equal("Campaigns", body.GetProperty("description").GetString());
        Assert.Equal("business", body.GetProperty("plan").GetString());
        Assert.Equal("active", body.GetProperty("status").GetString());
        Assert.Equal(0, body.GetProperty("memberCount").GetInt32());
        Assert.Equal(0, body.GetProperty("storageBytes").GetInt64());
        Assert.Equal(0, body.GetProperty("activeTransfers").GetInt32());
        Assert.EndsWith("Z", body.GetProperty("createdAt").GetString());

        var id = Guid.ParseExact(body.GetProperty("id").GetString()!, "n");
        var orgPlanId = await _db.Set<Organization>().Where(o => o.Id == _orgId).Select(o => o.PlanId).SingleAsync();
        Assert.Equal(orgPlanId, (await _db.Set<Workspace>().AsNoTracking().SingleAsync(w => w.Id == id)).PlanId);
        var audit = await _db.Set<OrgAuditEntry>().AsNoTracking().SingleAsync(a => a.Action == OrgAuditEntry.WorkspaceCreatedAction);
        Assert.Equal(_adminId, audit.ActorAppUserId);
        Assert.Equal(OrgAuditEntry.WorkspaceEntityType, audit.EntityType);
        Assert.Equal(id, audit.EntityId);
        Assert.Equal("Marketing", JsonDocument.Parse(audit.DetailsJson!).RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Create_ThenList_ShowsZeroUsage_GeneralFirst() // AC 1, first half
    {
        await Create(_adminId, "Marketing");
        await Create(_adminId, "Accounting");

        var items = await Items();

        Assert.Equal(["General", "Accounting", "Marketing"], items.Select(i => i.GetProperty("name").GetString()));
        Assert.Equal(2, items[0].GetProperty("memberCount").GetInt32());
        Assert.Equal(0, items[2].GetProperty("memberCount").GetInt32());
        Assert.Equal(0, items[2].GetProperty("storageBytes").GetInt64());
        Assert.Equal(0, items[2].GetProperty("activeTransfers").GetInt32());
    }

    [Fact]
    public async Task Create_NameTaken_Is409_WithExistingName()
    {
        Assert.Equal(HttpStatusCode.Created, (await Create(_adminId, "Marketing")).StatusCode);

        await AssertNameTaken(await Create(_adminId, "marketing"), "Marketing");

        Assert.Equal(2, await WorkspaceCount(_orgId));
        Assert.Equal(1, await CreatedAuditCount());
    }

    [Fact]
    public async Task Create_General_Is409() // EC-043-6
    {
        await AssertNameTaken(await Create(_adminId, "general"), "General");

        Assert.Equal(1, await WorkspaceCount(_orgId));
    }

    [Fact]
    public async Task Create_SameName_InAnotherOrg_Is201()
    {
        var planId = await _db.Set<Organization>().Where(o => o.Id == _orgId).Select(o => o.PlanId).SingleAsync();
        var other = new Organization { Id = Guid.NewGuid(), Slug = "other-ws", Name = "Other", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(other);
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = other.Id, AppUserId = _outsiderId, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        Assert.Equal(HttpStatusCode.Created, (await Create(_adminId, "Marketing")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Create(_outsiderId, "Marketing", other.Id)).StatusCode);
    }

    [Fact]
    public async Task Create_ParallelSameName_OneWins()
    {
        var responses = await Task.WhenAll(Create(_adminId, "Marketing"), Create(_adminId, "Marketing"));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        Assert.Equal(2, await WorkspaceCount(_orgId));
        Assert.Equal(1, await CreatedAuditCount());
    }

    [Theory]
    [InlineData("")]
    [InlineData("aaaaaaaaaabbbbbbbbbbccccccccccddddddddddeeeeeeeeeeffffffffffgggggggggghhhhhhhhhhi")]
    public async Task Create_InvalidName_Is400(string name)
    {
        var response = await Create(_adminId, name);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("name", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(1, await WorkspaceCount(_orgId));
    }

    [Fact]
    public async Task List_CountsWorkspaceUsage()
    {
        var salesId = await SeedWorkspaceAsync(_orgId, "Sales");
        await SeedActiveTransferAsync(salesId, 1234);

        var items = await Items();

        Assert.Equal(0, items[0].GetProperty("storageBytes").GetInt64());
        Assert.Equal(0, items[0].GetProperty("activeTransfers").GetInt32());
        Assert.Equal(1234, items[1].GetProperty("storageBytes").GetInt64());
        Assert.Equal(1, items[1].GetProperty("activeTransfers").GetInt32());
    }

    [Fact]
    public async Task List_ArchivedRow_ShowsArchived_LeftMemberNotCounted()
    {
        await SeedWorkspaceAsync(_orgId, "Old", status: 1);
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = _orgId, AppUserId = _outsiderId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow, LeftAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        var items = await Items();

        Assert.Equal(2, items[0].GetProperty("memberCount").GetInt32());
        Assert.Equal("archived", items[1].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Access_NoCookie401_Member403_Outsider404()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await List(null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await List(_memberId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await List(_outsiderId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Create(null, "Marketing")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Create(_memberId, "Marketing")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Create(_outsiderId, "Marketing")).StatusCode);
        Assert.Equal(1, await WorkspaceCount(_orgId));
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
