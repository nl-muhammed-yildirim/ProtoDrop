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

    private async Task SeedActiveTransferAsync(Guid workspaceId, long sizeBytes, byte status = 1, DateTime? createdAtUtc = null)
    {
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = $"transfers/{Guid.NewGuid():N}/f", SizeBytes = sizeBytes, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
        var transfer = new Transfer
        {
            Id = Guid.NewGuid(),
            LinkId = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Status = status,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(10),
            MaxDownloads = 5,
            SenderName = "Member",
            OwnerAppUserId = _memberId,
            WorkspaceId = workspaceId,
            TotalBytes = sizeBytes,
            FileCount = 1,
            CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow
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
    public async Task List_MetersScopedPerWorkspace_AllowedAndSent30d()
    {
        var sales = await SeedWorkspaceAsync(_orgId, "Sales");
        var ops = await SeedWorkspaceAsync(_orgId, "Ops");
        await SeedActiveTransferAsync(sales, 1234);
        await SeedActiveTransferAsync(ops, 500, status: TransferStatus.Expired);
        await SeedActiveTransferAsync(ops, 700, createdAtUtc: DateTime.UtcNow.AddDays(-31));

        var items = (await Items()).ToDictionary(i => i.GetProperty("name").GetString()!);

        Assert.Equal([0L, 0L, 0L, 0L], Meters(items["General"]));
        Assert.Equal([1234L, 1234L, 1L, 1L], Meters(items["Sales"]));
        Assert.Equal([700L, 500L, 1L, 1L], Meters(items["Ops"]));
        var allowed = items.Values.Select(i => i.GetProperty("storageAllowedBytes").GetInt64()).Distinct().ToList();
        Assert.Single(allowed);
        Assert.True(allowed[0] > 0);
        Assert.All(items.Values, i => Assert.True(i.GetProperty("activeTransfersAllowed").ValueKind is JsonValueKind.Null or JsonValueKind.Number));
    }

    private static long[] Meters(JsonElement w) =>
        [w.GetProperty("storageBytes").GetInt64(), w.GetProperty("sentBytes30d").GetInt64(), w.GetProperty("activeTransfers").GetInt64(), w.GetProperty("sentCount30d").GetInt64()];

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
        Assert.Equal(JsonValueKind.Object, body.GetProperty("limitsOverrides").ValueKind);
        Assert.Empty(body.GetProperty("limitsOverrides").EnumerateObject());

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
    public async Task List_LimitsOverrides_PresentKeys_EmptyObjectWhenNone()
    {
        var legal = await SeedWorkspaceAsync(_orgId, "Legal");
        var row = await _db.Set<Workspace>().SingleAsync(w => w.Id == legal);
        row.LimitsOverrides = "{\"storageQuota\":0,\"retentionDays\":3}";
        await _db.SaveChangesAsync();

        var items = (await Items()).ToDictionary(i => i.GetProperty("name").GetString()!);

        var overrides = items["Legal"].GetProperty("limitsOverrides");
        Assert.Equal(2, overrides.EnumerateObject().Count());
        Assert.Equal(3, overrides.GetProperty("retentionDays").GetInt64());
        Assert.Equal(0, overrides.GetProperty("storageQuota").GetInt64());
        Assert.Equal(0, items["Legal"].GetProperty("storageAllowedBytes").GetInt64());
        Assert.Empty(items["General"].GetProperty("limitsOverrides").EnumerateObject());
    }

    [Fact]
    public async Task List_ArchivedRow_InvalidStoredOverrides_FailsClosed500()
    {
        var old = await SeedWorkspaceAsync(_orgId, "Old", status: 1);
        var row = await _db.Set<Workspace>().SingleAsync(w => w.Id == old);
        row.LimitsOverrides = "{\"diskSpace\":1}";
        await _db.SaveChangesAsync();

        var response = await List(_adminId);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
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

    // ---- US-043-03: endpoints 70 (archive) and 71 (assign) ----

    private Task<HttpResponseMessage> Assign(Guid? caller, Guid wsId, Guid userId, Guid? orgId = null) =>
        _client!.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{orgId ?? _orgId}/workspaces/{wsId}/members/{userId}", caller));

    private Task<HttpResponseMessage> Archive(Guid? caller, Guid wsId, Guid? orgId = null) =>
        _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{orgId ?? _orgId}/workspaces/{wsId}/archive", caller));

    private Task<Guid?> MemberWorkspace(Guid userId) =>
        _db.Set<OrgMember>().AsNoTracking().Where(m => m.OrganizationId == _orgId && m.AppUserId == userId).Select(m => m.WorkspaceId).SingleAsync();

    private Task<int> AuditCount(string action) =>
        _db.Set<OrgAuditEntry>().AsNoTracking().CountAsync(a => a.OrganizationId == _orgId && a.Action == action);

    [Fact]
    public async Task Assign_Is200_Audited_ListCountsMove()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        var response = await Assign(_adminId, marketing, _memberId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(_memberId.ToString("n"), body.GetProperty("userId").GetString());
        Assert.Equal(marketing.ToString("n"), body.GetProperty("workspaceId").GetString());
        Assert.Equal("Marketing", body.GetProperty("workspaceName").GetString());
        Assert.Equal(marketing, await MemberWorkspace(_memberId));
        var audit = await _db.Set<OrgAuditEntry>().AsNoTracking().SingleAsync(a => a.Action == OrgAuditEntry.WorkspaceMemberChangedAction);
        Assert.Equal(_adminId, audit.ActorAppUserId);
        Assert.Equal(OrgAuditEntry.MemberEntityType, audit.EntityType);
        Assert.Equal(_memberId, audit.EntityId);
        var details = JsonDocument.Parse(audit.DetailsJson!).RootElement;
        Assert.Equal(JsonValueKind.Null, details.GetProperty("from").ValueKind);
        Assert.Equal(marketing.ToString("n"), details.GetProperty("to").GetString());

        var items = await Items();
        Assert.Equal(1, items[0].GetProperty("memberCount").GetInt32());
        Assert.Equal(1, items[1].GetProperty("memberCount").GetInt32());
    }

    [Fact]
    public async Task Assign_ToGeneral_StoresNull()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");
        await Assign(_adminId, marketing, _memberId);

        var response = await Assign(_adminId, _generalId, _memberId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("General", (await JsonOf(response)).GetProperty("workspaceName").GetString());
        Assert.Null(await MemberWorkspace(_memberId));
        Assert.Equal(2, await AuditCount(OrgAuditEntry.WorkspaceMemberChangedAction));
    }

    [Fact]
    public async Task Assign_Same_Is200_NoSecondAudit()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");
        await Assign(_adminId, marketing, _memberId);

        var again = await Assign(_adminId, marketing, _memberId);
        var general = await Assign(_adminId, _generalId, _adminId); // already General (null)

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(HttpStatusCode.OK, general.StatusCode);
        Assert.Equal(1, await AuditCount(OrgAuditEntry.WorkspaceMemberChangedAction));
    }

    [Fact]
    public async Task Assign_ArchivedWorkspace_400_Validation()
    {
        var old = await SeedWorkspaceAsync(_orgId, "Old", status: Workspace.ArchivedStatus);

        var response = await Assign(_adminId, old, _memberId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("workspaceId", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Null(await MemberWorkspace(_memberId));
        Assert.Equal(0, await AuditCount(OrgAuditEntry.WorkspaceMemberChangedAction));
    }

    [Fact]
    public async Task Assign_UnknownWorkspaceOrOtherOrg_404()
    {
        var planId = await _db.Set<Organization>().Where(o => o.Id == _orgId).Select(o => o.PlanId).SingleAsync();
        var other = new Organization { Id = Guid.NewGuid(), Slug = "other-assign", Name = "Other", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(other);
        await _db.SaveChangesAsync();
        var foreign = await SeedWorkspaceAsync(other.Id, "Foreign");

        Assert.Equal(HttpStatusCode.NotFound, (await Assign(_adminId, Guid.NewGuid(), _memberId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Assign(_adminId, foreign, _memberId)).StatusCode);
        Assert.Null(await MemberWorkspace(_memberId));
    }

    [Fact]
    public async Task Assign_LeftOrUnknownMember_404()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = _orgId, AppUserId = _outsiderId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow, LeftAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await Assign(_adminId, marketing, _outsiderId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Assign(_adminId, marketing, Guid.NewGuid())).StatusCode);
        Assert.Equal(0, await AuditCount(OrgAuditEntry.WorkspaceMemberChangedAction));
    }

    [Fact]
    public async Task Assign_NoCookie401_Member403_Outsider404()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Assign(null, marketing, _memberId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assign(_memberId, marketing, _memberId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Assign(_outsiderId, marketing, _memberId)).StatusCode);
        Assert.Null(await MemberWorkspace(_memberId));
    }

    [Fact]
    public async Task Archive_Is200_MembersReHomed_TransfersUntouched_Audited()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");
        await Assign(_adminId, marketing, _memberId);
        await SeedActiveTransferAsync(marketing, 500);

        var response = await Archive(_adminId, marketing);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(marketing.ToString("n"), body.GetProperty("id").GetString());
        Assert.Equal("archived", body.GetProperty("status").GetString());
        Assert.Equal(1, body.GetProperty("reHomedMembers").GetInt32());
        Assert.Equal(Workspace.ArchivedStatus, await _db.Set<Workspace>().AsNoTracking().Where(w => w.Id == marketing).Select(w => w.Status).SingleAsync());
        Assert.Null(await MemberWorkspace(_memberId));
        var transfer = await _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.WorkspaceId == marketing);
        Assert.Equal(1, transfer.Status);
        var audit = await _db.Set<OrgAuditEntry>().AsNoTracking().SingleAsync(a => a.Action == OrgAuditEntry.WorkspaceArchivedAction);
        Assert.Equal(OrgAuditEntry.WorkspaceEntityType, audit.EntityType);
        Assert.Equal(marketing, audit.EntityId);
        var details = JsonDocument.Parse(audit.DetailsJson!).RootElement;
        Assert.Equal("Marketing", details.GetProperty("name").GetString());
        Assert.Equal(1, details.GetProperty("reHomedMembers").GetInt32());
    }

    [Fact]
    public async Task Archive_General_400_Validation() // EC-043-6
    {
        var response = await Archive(_adminId, _generalId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("workspaceId", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(0, await AuditCount(OrgAuditEntry.WorkspaceArchivedAction));
    }

    [Fact]
    public async Task Archive_Twice_Is200_OneAuditRow()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        Assert.Equal(HttpStatusCode.OK, (await Archive(_adminId, marketing)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Archive(_adminId, marketing)).StatusCode);

        Assert.Equal(1, await AuditCount(OrgAuditEntry.WorkspaceArchivedAction));
    }

    [Fact]
    public async Task Archive_UnknownOrOtherOrg_404()
    {
        var planId = await _db.Set<Organization>().Where(o => o.Id == _orgId).Select(o => o.PlanId).SingleAsync();
        var other = new Organization { Id = Guid.NewGuid(), Slug = "other-archive", Name = "Other", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(other);
        await _db.SaveChangesAsync();
        var foreign = await SeedWorkspaceAsync(other.Id, "Foreign");

        Assert.Equal(HttpStatusCode.NotFound, (await Archive(_adminId, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Archive(_adminId, foreign)).StatusCode);
        Assert.Equal(Workspace.ActiveStatus, await _db.Set<Workspace>().AsNoTracking().Where(w => w.Id == foreign).Select(w => w.Status).SingleAsync());
    }

    [Fact]
    public async Task Archive_NoCookie401_Member403_Outsider404()
    {
        var marketing = await SeedWorkspaceAsync(_orgId, "Marketing");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Archive(null, marketing)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Archive(_memberId, marketing)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Archive(_outsiderId, marketing)).StatusCode);
        Assert.Equal(Workspace.ActiveStatus, await _db.Set<Workspace>().AsNoTracking().Where(w => w.Id == marketing).Select(w => w.Status).SingleAsync());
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
