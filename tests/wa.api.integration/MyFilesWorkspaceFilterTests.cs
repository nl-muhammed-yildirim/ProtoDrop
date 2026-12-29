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

/// <summary>US-043-04 (FR-043-6, AC-043-3): endpoint 14 narrowed by workspace over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class MyFilesWorkspaceFilterTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _adminId;
    private Guid _memberId;
    private Guid _personalId;
    private Guid _orgId;
    private Guid _generalId;
    private Guid _salesId;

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

        _adminId = await SeedUserAsync("mf-admin@x.com");
        _memberId = await SeedUserAsync("mf-member@x.com");
        _personalId = await SeedUserAsync("mf-personal@x.com");
        _orgId = await SeedOrgAsync();
        _generalId = await SeedWorkspaceAsync(Workspace.GeneralName);
        _salesId = await SeedWorkspaceAsync("Sales");
        var member = await _db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == _orgId && m.AppUserId == _memberId);
        member.WorkspaceId = _salesId;
        await _db.SaveChangesAsync();

        await SeedTransferAsync(_memberId, _generalId, "member-general");
        await SeedTransferAsync(_memberId, _salesId, "member-sales");
        await SeedTransferAsync(_adminId, _generalId, "admin-general");
        await SeedTransferAsync(_adminId, _salesId, "admin-sales");
        await SeedTransferAsync(_personalId, null, "personal");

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
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Files User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedOrgAsync()
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-mf", Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        _db.Set<OrgMember>().AddRange(
            new OrgMember { OrganizationId = org.Id, AppUserId = _adminId, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow },
            new OrgMember { OrganizationId = org.Id, AppUserId = _memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        foreach (var userId in new[] { _adminId, _memberId })
        {
            var user = await _db.Set<AppUser>().SingleAsync(u => u.Id == userId);
            user.PrimaryOrgId = org.Id;
        }

        await _db.SaveChangesAsync();
        return org.Id;
    }

    private async Task<Guid> SeedWorkspaceAsync(string name)
    {
        var planId = await _db.Set<Organization>().Where(o => o.Id == _orgId).Select(o => o.PlanId).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<Workspace>().Add(new Workspace { Id = id, OrganizationId = _orgId, Name = name, PlanId = planId, Status = Workspace.ActiveStatus, CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task SeedTransferAsync(Guid ownerId, Guid? workspaceId, string fileName)
    {
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = $"transfers/{Guid.NewGuid():N}/f", SizeBytes = 10, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
        var transfer = new Transfer
        {
            Id = Guid.NewGuid(),
            LinkId = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Status = 1,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(10),
            MaxDownloads = 5,
            SenderName = "Sender",
            OwnerAppUserId = ownerId,
            WorkspaceId = workspaceId,
            TotalBytes = 10,
            FileCount = 1,
            CreatedAtUtc = DateTime.UtcNow
        };
        _db.Set<BlobRef>().Add(blob);
        _db.Set<Transfer>().Add(transfer);
        await _db.SaveChangesAsync();
        _db.Set<FileItem>().Add(new FileItem { Id = Guid.NewGuid(), TransferId = transfer.Id, BlobRefId = blob.Id, OriginalName = fileName, SizeBytes = 10, SortOrder = 0 });
        await _db.SaveChangesAsync();
    }

    private static string Cookie(Guid id)
    {
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private Task<HttpResponseMessage> Get(Guid caller, string query = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/transfers" + query);
        request.Headers.Add("Cookie", Cookie(caller));
        return _client!.SendAsync(request);
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static List<string> Names(JsonElement body) => body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()!).OrderBy(n => n, StringComparer.Ordinal).ToList();

    [Fact]
    public async Task Member_Default_SeesOnlyOwnWorkspace()
    {
        var response = await Get(_memberId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(["member-sales"], Names(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("workspaceFilter").ValueKind);
        Assert.All(body.GetProperty("items").EnumerateArray(), i => Assert.Equal("Sales", i.GetProperty("workspace").GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Member_WorkspaceParam_Ignored()
    {
        var body = await JsonOf(await Get(_memberId, $"?workspaceId={_generalId:N}"));

        Assert.Equal(["member-sales"], Names(body));
    }

    [Fact]
    public async Task Admin_Default_All_WithOptions()
    {
        var body = await JsonOf(await Get(_adminId));

        Assert.Equal(["admin-general", "admin-sales"], Names(body));
        var filter = body.GetProperty("workspaceFilter");
        Assert.Equal("all", filter.GetProperty("selected").GetString());
        Assert.Equal(["General", "Sales"], filter.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("name").GetString()).ToList());
    }

    [Fact]
    public async Task Admin_PicksWorkspace_FiltersRows()
    {
        var body = await JsonOf(await Get(_adminId, $"?workspaceId={_salesId:N}"));

        Assert.Equal(["admin-sales"], Names(body));
        Assert.Equal(_salesId.ToString("n"), body.GetProperty("workspaceFilter").GetProperty("selected").GetString());
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("11111111111111111111111111111111")]
    public async Task Admin_ForeignOrMalformedWorkspace_400_Validation(string value)
    {
        var response = await Get(_adminId, $"?workspaceId={value}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ArchivedWorkspace_RowFlaggedArchived()
    {
        var sales = await _db.Set<Workspace>().SingleAsync(w => w.Id == _salesId);
        sales.Status = 1;
        await _db.SaveChangesAsync();

        var body = await JsonOf(await Get(_adminId, $"?workspaceId={_salesId:N}"));

        var workspace = body.GetProperty("items")[0].GetProperty("workspace");
        Assert.True(workspace.GetProperty("archived").GetBoolean());
        Assert.Equal("Sales", workspace.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Personal_Unchanged_NoWorkspaceKeys()
    {
        var body = await JsonOf(await Get(_personalId));

        Assert.Equal(["personal"], Names(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("workspaceFilter").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("items")[0].GetProperty("workspace").ValueKind);
    }

    private sealed class TestFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(new RecordingPublisher());
            });
        }
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken) =>
            Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
    }
}
