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
/// US-043-02 (FR-043-4, AC-043-5, EC-043-5): a workspace's LimitsOverrides change the limits its members send with (override, then workspace plan, then org plan, then personal);
/// a 0 override turns new sends off with 409 WORKSPACE_DISABLED. The overrides are written straight to the column (endpoint 69 is not built). Fresh Azurite + SQL 2022 per fact.
/// </summary>
public class WorkspaceLimitsOverrideTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";
    private const long SixtyGb = 64_424_509_440L;
    private const long HundredGb = 107_374_182_400L;

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _memberA;
    private Guid _memberB;
    private Guid _wsA;
    private Guid _wsB;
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

        // Org on Business, its General workspace on Free: an inherited key shows the workspace plan, not the org plan.
        (_memberA, _wsA) = await SeedOrgWithMemberAsync("acme-ovr", "ovr-a@x.com");
        (_memberB, _wsB) = await SeedOrgWithMemberAsync("beta-ovr", "ovr-b@x.com");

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

    private async Task<(Guid MemberId, Guid WorkspaceId)> SeedOrgWithMemberAsync(string slug, string email)
    {
        var org = new Organization { Id = Guid.NewGuid(), Slug = slug, Name = slug, PlanId = _businessPlanId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        var ws = new Workspace { Id = Guid.NewGuid(), OrganizationId = org.Id, Name = Workspace.GeneralName, PlanId = _freePlanId, Status = Workspace.ActiveStatus, CreatedAtUtc = DateTime.UtcNow };
        var user = new AppUser { Id = Guid.NewGuid(), Email = email, DisplayName = "Ovr User", PlanId = _freePlanId, Theme = "system", PrimaryOrgId = org.Id, CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        await _db.SaveChangesAsync();
        _db.Set<Workspace>().Add(ws);
        _db.Set<AppUser>().Add(user);
        await _db.SaveChangesAsync();
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = org.Id, AppUserId = user.Id, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return (user.Id, ws.Id);
    }

    private Task SetOverridesAsync(Guid workspaceId, string? json) =>
        _db.Set<Workspace>().Where(w => w.Id == workspaceId).ExecuteUpdateAsync(s => s.SetProperty(w => w.LimitsOverrides, json));

    private static string Cookie(Guid id)
    {
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private Task<HttpResponseMessage> Post(string url, Guid userId, object body, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        request.Headers.Add("Cookie", Cookie(userId));
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return _client!.SendAsync(request);
    }

    private Task<HttpResponseMessage> Draft(Guid userId, long sizeBytes, bool? personal = null) =>
        Post("/api/v1/transfers/draft", userId, personal is null
            ? new { files = new[] { new { name = "big.bin", sizeBytes, contentType = "application/octet-stream" } } }
            : new { files = new[] { new { name = "big.bin", sizeBytes, contentType = "application/octet-stream" } }, personal });

    private Task<HttpResponseMessage> Send(Guid transferId, Guid userId) =>
        Post($"/api/v1/transfers/{transferId:N}/send", userId, new { emails = Array.Empty<string>() }, $"key-{Guid.NewGuid():N}");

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

    private Task<Transfer> Reload(Guid id) => _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.Id == id);

    [Fact]
    public async Task Draft_Override100Gb_60GbSingleFile_Created() // story AC 1: the Free workspace plan alone gives 422
    {
        using (var before = await Draft(_memberA, SixtyGb))
            Assert.Equal((HttpStatusCode)422, before.StatusCode);
        await SetOverridesAsync(_wsA, $$"""{"maxTransferSize":{{HundredGb}}}""");

        using var response = await Draft(_memberA, SixtyGb);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Draft_OtherOrgWithoutOverride_60Gb_422()
    {
        await SetOverridesAsync(_wsA, $$"""{"maxTransferSize":{{HundredGb}}}""");

        using var response = await Draft(_memberB, SixtyGb);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }

    [Fact]
    public async Task Draft_PersonalFlag_IgnoresOverride_422()
    {
        await SetOverridesAsync(_wsA, $$"""{"maxTransferSize":{{HundredGb}}}""");

        using var response = await Draft(_memberA, SixtyGb, personal: true);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }

    [Fact]
    public async Task Me_ShowsOverride_AndInheritsOtherKeysFromWorkspacePlan()
    {
        await SetOverridesAsync(_wsA, $$"""{"maxTransferSize":{{HundredGb}}}""");
        var freeJson = await _db.Set<Plan>().Where(p => p.Id == _freePlanId).Select(p => p.LimitsJson).SingleAsync();
        var free = JsonDocument.Parse(freeJson).RootElement;
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.Add("Cookie", Cookie(_memberA));

        using var response = await _client!.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var limits = (await JsonOf(response)).GetProperty("workspace").GetProperty("limits");
        Assert.Equal(HundredGb, limits.GetProperty("maxTransferSize").GetInt64());
        Assert.Equal(free.GetProperty("storageQuota").GetInt64(), limits.GetProperty("storageQuota").GetInt64());
        Assert.Equal(free.GetProperty("retentionDays").GetInt32(), limits.GetProperty("retentionDays").GetInt32());
    }

    [Fact]
    public async Task Draft_StorageQuotaZero_409_WorkspaceDisabled()
    {
        await SetOverridesAsync(_wsA, """{"storageQuota":0}""");

        using var response = await Draft(_memberA, 100);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("WORKSPACE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Send_StorageQuotaZero_409_ExistingTransferUntouched()
    {
        var activeId = await SeedActiveOrgTransferAsync(_memberA, _wsA, 1_000);
        var draftId = await SeedDraftAsync(100);
        var before = await Reload(activeId);
        await SetOverridesAsync(_wsA, """{"storageQuota":0}""");

        using var response = await Send(draftId, _memberA);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("WORKSPACE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
        var after = await Reload(activeId);
        Assert.Equal(1, after.Status);
        Assert.Equal(before.ExpiresAtUtc, after.ExpiresAtUtc);
        Assert.Equal(0, (await Reload(draftId)).Status);
    }

    [Fact]
    public async Task ArchivedWorkspace_OverrideIgnored()
    {
        await _db.Set<Workspace>().Where(w => w.Id == _wsA).ExecuteUpdateAsync(s => s.SetProperty(w => w.Status, (byte)1));
        await SetOverridesAsync(_wsA, $$"""{"maxTransferSize":{{HundredGb}}}""");
        // An archived workspace has no sending workspace; the member falls back to the personal plan, so no override and no 409 apply.
        using var response = await Draft(_memberA, SixtyGb);
        Assert.Equal((HttpStatusCode)422, response.StatusCode);

        await SetOverridesAsync(_wsA, """{"storageQuota":0}""");
        using var second = await Draft(_memberA, 100);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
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
