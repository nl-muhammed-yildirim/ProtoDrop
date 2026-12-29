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
/// US-043-03 (FR-043-2, FR-043-7, story ACs/ECs): a member's send is attributed to the workspace they are assigned to, with that workspace's limits;
/// unassigned or archived falls back to General. Fresh Azurite + SQL 2022 per fact.
/// </summary>
public class WorkspaceSendAttributionTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";
    private const long SixtyGb = 64_424_509_440L; // Business MAX_TRANSFER_SIZE allows it; Free (5 GB) does not.

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _adminId;
    private Guid _memberId;
    private Guid _orgId;
    private Guid _generalId;
    private Guid _marketingId;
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

        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-wsa", Name = "Acme", PlanId = _businessPlanId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        await _db.SaveChangesAsync();
        _orgId = org.Id;
        _generalId = await SeedWorkspaceAsync(Workspace.GeneralName, _freePlanId); // General on Free: only the Marketing assignment can pass a 60 GB send
        _marketingId = await SeedWorkspaceAsync("Marketing", _businessPlanId);
        _adminId = await SeedUserAsync("wsa-admin@x.com", OrgMemberRole.OrgAdmin);
        _memberId = await SeedUserAsync("wsa-member@x.com", OrgMemberRole.Member);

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

    private async Task<Guid> SeedUserAsync(string email, byte role, DateTime? leftAtUtc = null, Guid? workspaceId = null)
    {
        var id = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Wsa User", PlanId = _freePlanId, Theme = "system", PrimaryOrgId = _orgId, CreatedAtUtc = DateTime.UtcNow });
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = _orgId, AppUserId = id, Role = role, JoinedAtUtc = DateTime.UtcNow, LeftAtUtc = leftAtUtc, WorkspaceId = workspaceId });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedWorkspaceAsync(string name, Guid planId)
    {
        var id = Guid.NewGuid();
        _db.Set<Workspace>().Add(new Workspace { Id = id, OrganizationId = _orgId, Name = name, PlanId = planId, Status = Workspace.ActiveStatus, CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private static string Cookie(Guid id)
    {
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, Guid? userId, object? body = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        if (userId is { } id) request.Headers.Add("Cookie", Cookie(id));
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return _client!.SendAsync(request);
    }

    private Task<HttpResponseMessage> Draft(Guid userId, long sizeBytes) =>
        Send(HttpMethod.Post, "/api/v1/transfers/draft", userId, new { files = new[] { new { name = "big.bin", sizeBytes, contentType = "application/octet-stream" } } });

    private Task<HttpResponseMessage> SendTransfer(Guid transferId, Guid userId) =>
        Send(HttpMethod.Post, $"/api/v1/transfers/{transferId:N}/send", userId, new { emails = Array.Empty<string>() }, $"key-{Guid.NewGuid():N}");

    private Task<HttpResponseMessage> Assign(Guid workspaceId, Guid userId) =>
        Send(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/workspaces/{workspaceId:N}/members/{userId:N}", _adminId);

    private Task<HttpResponseMessage> Archive(Guid workspaceId) =>
        Send(HttpMethod.Post, $"/api/v1/orgs/{_orgId}/workspaces/{workspaceId:N}/archive", _adminId);

    private Task<HttpResponseMessage> Me(Guid userId) => Send(HttpMethod.Get, "/api/v1/auth/me", userId);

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

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private Task<Transfer> Reload(Guid id) => _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.Id == id);

    private async Task AssertAssignedAsync(Guid userId, Guid workspaceId)
    {
        using var response = await Assign(workspaceId, userId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Migration_CreatesFkOmWs()
    {
        var fks = await _db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE name = 'FK_OM_WS' AND parent_object_id = OBJECT_ID('dbo.OrgMember')").SingleAsync();

        Assert.Equal(1, fks);
    }

    [Fact]
    public async Task Send_AssignedToMarketing_AttributedToMarketing_WithMarketingLimits() // story AC 1
    {
        using (var before = await Draft(_memberId, SixtyGb)) Assert.Equal((HttpStatusCode)422, before.StatusCode); // General on Free
        await AssertAssignedAsync(_memberId, _marketingId);

        using var draft = await Draft(_memberId, SixtyGb);
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var transferId = await SeedDraftAsync(SixtyGb);
        using var response = await SendTransfer(transferId, _memberId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(_marketingId, (await Reload(transferId)).WorkspaceId);
    }

    [Fact]
    public async Task Archive_ThenSend_AttributedToGeneral() // story AC 2
    {
        await AssertAssignedAsync(_memberId, _marketingId);
        using (var archived = await Archive(_marketingId)) Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        var transferId = await SeedDraftAsync(100);

        using var response = await SendTransfer(transferId, _memberId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(_generalId, (await Reload(transferId)).WorkspaceId);
    }

    [Fact]
    public async Task ArchivedWithoutReHome_FallsBackToGeneral()
    {
        await AssertAssignedAsync(_memberId, _marketingId);
        await _db.Set<Workspace>().Where(w => w.Id == _marketingId).ExecuteUpdateAsync(s => s.SetProperty(w => w.Status, Workspace.ArchivedStatus));
        var transferId = await SeedDraftAsync(100);

        using var response = await SendTransfer(transferId, _memberId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(_generalId, (await Reload(transferId)).WorkspaceId);
    }

    [Fact]
    public async Task Reassign_ExistingTransferKeepsWorkspace_NextSendUsesNew()
    {
        await AssertAssignedAsync(_memberId, _marketingId);
        var first = await SeedDraftAsync(100);
        using (var r1 = await SendTransfer(first, _memberId)) Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        await AssertAssignedAsync(_memberId, _generalId);
        var second = await SeedDraftAsync(100);

        using var r2 = await SendTransfer(second, _memberId);

        Assert.Equal(HttpStatusCode.Created, r2.StatusCode);
        Assert.Equal(_marketingId, (await Reload(first)).WorkspaceId);
        Assert.Equal(_generalId, (await Reload(second)).WorkspaceId);
    }

    [Fact]
    public async Task Unassigned_SendsFromGeneral()
    {
        var transferId = await SeedDraftAsync(100);

        using var response = await SendTransfer(transferId, _memberId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(_generalId, (await Reload(transferId)).WorkspaceId);
        Assert.Null(await _db.Set<OrgMember>().AsNoTracking().Where(m => m.AppUserId == _memberId).Select(m => m.WorkspaceId).SingleAsync());
    }

    [Fact]
    public async Task Me_ShowsAssignedWorkspace()
    {
        await AssertAssignedAsync(_memberId, _marketingId);

        using var response = await Me(_memberId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var workspace = (await JsonOf(response)).GetProperty("workspace");
        Assert.Equal("Marketing", workspace.GetProperty("name").GetString());
        Assert.Equal("business", workspace.GetProperty("planCode").GetString());
    }

    [Fact]
    public async Task Rejoin_ClearsWorkspace() // D9
    {
        var leftId = await SeedUserAsync("wsa-left@x.com", OrgMemberRole.Member, leftAtUtc: DateTime.UtcNow, workspaceId: _marketingId);
        using var invite = await Send(HttpMethod.Post, $"/api/v1/orgs/{_orgId}/members/invite", _adminId, new { emails = "wsa-left@x.com" });
        Assert.Equal(HttpStatusCode.OK, invite.StatusCode);
        var token = JsonSerializer.SerializeToElement(_factory!.Publisher.Published.Last(e => e.Type == EventType.OrgMemberInvited).Payload).GetProperty("token").GetString()!;

        using var accept = await Send(HttpMethod.Post, "/api/v1/orgs/invites/accept", leftId, new { token });

        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        var row = await _db.Set<OrgMember>().AsNoTracking().SingleAsync(m => m.AppUserId == leftId);
        Assert.Null(row.LeftAtUtc);
        Assert.Null(row.WorkspaceId);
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
