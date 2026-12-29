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

/// <summary>
/// US-040-04 (FR-040-8, AC-040-5, EC-040-1, story ECs): an org member's transfers are attributed to the General workspace of the primary org
/// and use the workspace plan (Business) and workspace quota; a personal send or a guest keeps the personal plan. Fresh Azurite + SQL 2022 per fact.
/// </summary>
public class OrgPlanAttributionTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";
    private const long HundredGb = 107_374_182_400L; // Business MAX_TRANSFER_SIZE (plan seed); Free allows 5 GB.

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _memberId;
    private Guid _outsiderId;
    private Guid _removedId;
    private Guid _orgId;
    private Guid _workspaceId;
    private Guid _businessPlanId;
    private Guid _freePlanId;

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

        _businessPlanId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        _freePlanId = await _db.Set<Plan>().Where(p => p.Code == Plan.DefaultCode).Select(p => p.Id).FirstAsync();

        _orgId = await SeedOrgAsync("acme-attr");
        _workspaceId = await SeedGeneralAsync(_orgId);
        _memberId = await SeedUserAsync("attr-member@x.com", _orgId);
        _outsiderId = await SeedUserAsync("attr-outsider@x.com", null);
        _removedId = await SeedUserAsync("attr-removed@x.com", _orgId);
        _db.Set<OrgMember>().AddRange(
            new OrgMember { OrganizationId = _orgId, AppUserId = _memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow },
            new OrgMember { OrganizationId = _orgId, AppUserId = _removedId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow, LeftAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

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

    private async Task<Guid> SeedUserAsync(string email, Guid? primaryOrgId)
    {
        var id = Guid.NewGuid();
        // The personal plan is Free on purpose: only the org attribution can make a 100 GB send pass.
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Attr User", PlanId = _freePlanId, Theme = "system", PrimaryOrgId = primaryOrgId, CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedOrgAsync(string slug)
    {
        var org = new Organization { Id = Guid.NewGuid(), Slug = slug, Name = slug, PlanId = _businessPlanId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        await _db.SaveChangesAsync();
        return org.Id;
    }

    private async Task<Guid> SeedGeneralAsync(Guid orgId)
    {
        var ws = new Workspace { Id = Guid.NewGuid(), OrganizationId = orgId, Name = Workspace.GeneralName, PlanId = _businessPlanId, Status = Workspace.ActiveStatus, CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Workspace>().Add(ws);
        await _db.SaveChangesAsync();
        return ws.Id;
    }

    private static string Cookie(Guid id)
    {
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private Task<HttpResponseMessage> Post(string url, Guid? userId, object body, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        if (userId is { } id) request.Headers.Add("Cookie", Cookie(id));
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return _client!.SendAsync(request);
    }

    private Task<HttpResponseMessage> Draft(Guid? userId, long sizeBytes, bool? personal = null) =>
        Post("/api/v1/transfers/draft", userId, personal is null
            ? new { files = new[] { new { name = "big.bin", sizeBytes, contentType = "application/octet-stream" } } }
            : new { files = new[] { new { name = "big.bin", sizeBytes, contentType = "application/octet-stream" } }, personal });

    private Task<HttpResponseMessage> Send(Guid transferId, Guid? userId, bool? personal = null) =>
        Post($"/api/v1/transfers/{transferId:N}/send", userId, personal is null ? new { emails = Array.Empty<string>() } : new { emails = Array.Empty<string>(), personal }, $"key-{Guid.NewGuid():N}");

    private async Task<Guid> SeedDraftAsync(long totalBytes)
    {
        var id = Guid.NewGuid();
        _db.Set<Transfer>().Add(new Transfer
        {
            Id = id,
            LinkId = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Status = 0,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(30),
            MaxDownloads = 1,
            SenderName = "Guest",
            TotalBytes = totalBytes,
            FileCount = 0,
            CreatedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedActiveOrgTransferAsync(Guid owner, Guid workspaceId, long sizeBytes)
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
            OwnerAppUserId = owner,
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
        return transfer.Id;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private Task<HttpResponseMessage> Me(Guid userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.Add("Cookie", Cookie(userId));
        return _client!.SendAsync(request);
    }

    private Task<Transfer> Reload(Guid id) => _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.Id == id);

    // ---- D1 schema ----

    [Fact]
    public async Task Migration_CreatesFkTWs_AndIxTransferWs()
    {
        var fks = await _db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE name = 'FK_T_WS' AND parent_object_id = OBJECT_ID('dbo.Transfer')").SingleAsync();
        var ixs = await _db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.indexes WHERE name = 'IX_Transfer_WS' AND object_id = OBJECT_ID('dbo.Transfer')").SingleAsync();

        Assert.Equal(1, fks);
        Assert.Equal(1, ixs);
    }

    // ---- FR-040-8 / US AC1 / AC2: draft limits ----

    [Fact]
    public async Task Draft_OrgMember_100Gb_Created()
    {
        using var response = await Draft(_memberId, HundredGb);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Draft_PersonalFlag_100Gb_422()
    {
        using var response = await Draft(_memberId, HundredGb, personal: true);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Equal("TRANSFER_SIZE_EXCEEDED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Draft_Guest_100Gb_422() // story alt: a guest is never org-scoped
    {
        using var response = await Draft(null, HundredGb);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }

    // ---- AC-040-5 / US AC1: send ----

    [Fact]
    public async Task Send_OrgMember_100Gb_Created_AttributedToGeneral()
    {
        var transferId = await SeedDraftAsync(HundredGb);

        using var response = await Send(transferId, _memberId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var row = await Reload(transferId);
        Assert.Equal(_workspaceId, row.WorkspaceId);
        Assert.Equal(_memberId, row.OwnerAppUserId);
        var published = _factory!.Publisher.Published.Last(e => e.Type == EventType.TransferCreated);
        Assert.Equal("org", JsonSerializer.SerializeToElement(published.Payload).GetProperty("attribution").GetString());
    }

    [Fact]
    public async Task Send_Personal_100Gb_422_TransferSizeExceeded() // US AC2
    {
        var transferId = await SeedDraftAsync(HundredGb);

        using var response = await Send(transferId, _memberId, personal: true);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Equal("TRANSFER_SIZE_EXCEEDED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Send_Personal_Small_WorkspaceNull_AttributionPersonal() // US AC2
    {
        var transferId = await SeedDraftAsync(100);

        using var response = await Send(transferId, _memberId, personal: true);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null((await Reload(transferId)).WorkspaceId);
        var published = _factory!.Publisher.Published.Last(e => e.Type == EventType.TransferCreated);
        Assert.Equal("personal", JsonSerializer.SerializeToElement(published.Payload).GetProperty("attribution").GetString());
    }

    // ---- EC-040-1: primary org wins ----

    [Fact]
    public async Task TwoOrgs_AttributionFollowsPrimaryOrg()
    {
        var orgB = await SeedOrgAsync("beta-attr");
        var generalB = await SeedGeneralAsync(orgB);
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = orgB, AppUserId = _memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        var transferId = await SeedDraftAsync(100);

        using var response = await Send(transferId, _memberId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var workspaceId = (await Reload(transferId)).WorkspaceId;
        Assert.Equal(_workspaceId, workspaceId); // PrimaryOrgId = org A
        Assert.NotEqual(generalB, workspaceId);
    }

    // ---- Story EC: mid-flight downgrade ----

    [Fact]
    public async Task MidFlightDowngrade_NewDraftRejected_ActiveTransferUntouched()
    {
        var activeId = await SeedActiveOrgTransferAsync(_memberId, _workspaceId, 1_000);
        var before = await Reload(activeId);
        // Endpoint 58 is not built: set the org plan AND the General workspace plan to Free directly.
        await _db.Set<Organization>().Where(o => o.Id == _orgId).ExecuteUpdateAsync(s => s.SetProperty(o => o.PlanId, _freePlanId));
        await _db.Set<Workspace>().Where(w => w.Id == _workspaceId).ExecuteUpdateAsync(s => s.SetProperty(w => w.PlanId, _freePlanId));

        using var response = await Draft(_memberId, HundredGb);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        var after = await Reload(activeId);
        Assert.Equal(1, after.Status);
        Assert.Equal(before.ExpiresAtUtc, after.ExpiresAtUtc);
    }

    // ---- FR-043-4 / D5: meters ----

    [Fact]
    public async Task Store_PersonalMeterExcludesWorkspaceTransfers_WorkspaceMeterCountsThem()
    {
        await SeedActiveOrgTransferAsync(_memberId, _workspaceId, 1_000);
        var store = new TransferStore(new Factory(_sql.GetConnectionString()));

        Assert.Equal(0, await store.GetActiveStorageBytesAsync(_memberId, CancellationToken.None));
        Assert.Equal(0, await store.GetActiveTransferCountAsync(_memberId, CancellationToken.None));
        Assert.Equal(1_000, await store.GetWorkspaceActiveStorageBytesAsync(_workspaceId, CancellationToken.None));
        Assert.Equal(1, await store.GetWorkspaceActiveTransferCountAsync(_workspaceId, CancellationToken.None));
    }

    // ---- D7: me contract ----

    [Fact]
    public async Task Me_OrgMember_HasWorkspaceGeneral()
    {
        using var response = await Me(_memberId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var workspace = (await JsonOf(response)).GetProperty("workspace");
        Assert.Equal(_workspaceId.ToString("n"), workspace.GetProperty("id").GetString());
        Assert.Equal("General", workspace.GetProperty("name").GetString());
        Assert.Equal("business", workspace.GetProperty("planCode").GetString());
        Assert.Equal(HundredGb, workspace.GetProperty("limits").GetProperty("maxTransferSize").GetInt64());
    }

    [Fact]
    public async Task Me_Outsider_HasNoWorkspaceKey()
    {
        using var response = await Me(_outsiderId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await JsonOf(response)).TryGetProperty("workspace", out _));
    }

    [Fact]
    public async Task Me_RemovedMember_HasNoWorkspaceKey() // story EC: a removed member is personal
    {
        using var response = await Me(_removedId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await JsonOf(response)).TryGetProperty("workspace", out _));
    }

    private sealed class Factory(string connectionString) : IDbContextFactory<WaDbContext>
    {
        public WaDbContext CreateDbContext() => new(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connectionString).Options);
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
