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
using wa.application.UseCases.Organizations;
using wa.domain;
using wa.domain.Scim;
using wa.domain.Errors;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>US-040-02 (AC-040-2/4, EC-040-1/2, story ECs, owner decisions 1A/2A): the organization member routes over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class OrgMemberEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _adminId;
    private Guid _memberId;
    private Guid _inviteeId;
    private Guid _outsiderId;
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

        _sql = new SharedMsSql();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        _adminId = await SeedUserAsync("orgm-admin@x.com");
        _memberId = await SeedUserAsync("orgm-member@x.com");
        _inviteeId = await SeedUserAsync("orgm-invitee@x.com");
        _outsiderId = await SeedUserAsync("orgm-outsider@x.com");
        _orgId = await SeedOrgAsync();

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
        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-members", Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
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

    private Task<HttpResponseMessage> Invite(Guid? caller, string emails) =>
        _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/orgs/{_orgId}/members/invite", caller, JsonSerializer.Serialize(new { emails })));

    private Task<HttpResponseMessage> Accept(Guid? caller, string token) =>
        _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/orgs/invites/accept", caller, JsonSerializer.Serialize(new { token })));

    private Task<HttpResponseMessage> ListMine(Guid? caller) => _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/orgs", caller));

    private Task<HttpResponseMessage> ListMembers(Guid? caller, HttpClient? client = null) =>
        (client ?? _client!).SendAsync(Req(HttpMethod.Get, $"/api/v1/orgs/{_orgId}/members", caller));

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<string> CodeOf(HttpResponseMessage r) => (await JsonOf(r)).GetProperty("code").GetString()!;

    private string PublishedToken() =>
        JsonSerializer.SerializeToElement(_factory!.Publisher.Published.Last(e => e.Type == EventType.OrgMemberInvited).Payload).GetProperty("token").GetString()!;

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private Task<int> AuditCount(string action) => _db.Set<OrgAuditEntry>().AsNoTracking().CountAsync(a => a.OrganizationId == _orgId && a.Action == action);

    [Fact]
    public async Task ListMembers_ActiveLeftAndOpenInvite_EachRowWithRoleJoinedStatus() // AC1
    {
        var leftId = await SeedUserAsync("orgm-left@x.com");
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = _orgId, AppUserId = leftId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow.AddDays(-5), LeftAtUtc = DateTime.UtcNow.AddDays(-1) });
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var workspace = new Workspace { Id = Guid.NewGuid(), OrganizationId = _orgId, Name = "Design", PlanId = planId, Status = Workspace.ActiveStatus, CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Workspace>().Add(workspace);
        await _db.SaveChangesAsync();
        await _db.Set<OrgMember>().Where(m => m.OrganizationId == _orgId && m.AppUserId == _memberId)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.WorkspaceId, workspace.Id));
        _db.Set<AuthToken>().AddRange(
            new AuthToken { Id = Guid.NewGuid(), Email = "old@x.com", TokenHash = Hash("old-invite"), Purpose = AuthToken.OrgInvitePurpose, OrganizationId = _orgId, ExpiresAtUtc = DateTime.UtcNow.AddHours(-1), CreatedAtUtc = DateTime.UtcNow.AddDays(-8) },
            new AuthToken { Id = Guid.NewGuid(), Email = "used@x.com", TokenHash = Hash("used-invite"), Purpose = AuthToken.OrgInvitePurpose, OrganizationId = _orgId, ExpiresAtUtc = DateTime.UtcNow.AddDays(3), RedeemedAtUtc = DateTime.UtcNow, CreatedAtUtc = DateTime.UtcNow.AddDays(-1) });
        await _db.SaveChangesAsync();
        var sent = await Invite(_adminId, "new@x.com");
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var inviteId = (await JsonOf(sent)).GetProperty("invites")[0].GetProperty("inviteId").GetString();

        var response = await ListMembers(_adminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await JsonOf(response)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["orgm-admin@x.com", "orgm-member@x.com", "new@x.com", "orgm-left@x.com"], items.Select(i => i.GetProperty("email").GetString()));
        Assert.Equal(["active", "active", "invited", "left"], items.Select(i => i.GetProperty("status").GetString()));
        var admin = items[0];
        Assert.Equal(_adminId.ToString("N").ToLowerInvariant(), admin.GetProperty("userId").GetString());
        Assert.Equal("Org User", admin.GetProperty("name").GetString());
        Assert.Equal("orgAdmin", admin.GetProperty("role").GetString());
        Assert.NotEqual(JsonValueKind.Null, admin.GetProperty("joinedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, admin.GetProperty("inviteId").ValueKind);
        Assert.Equal(JsonValueKind.Null, admin.GetProperty("expiresAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, admin.GetProperty("workspaceId").ValueKind);
        Assert.Equal("member", items[1].GetProperty("role").GetString());
        Assert.Equal(workspace.Id.ToString("N").ToLowerInvariant(), items[1].GetProperty("workspaceId").GetString());
        var invite = items[2];
        Assert.Equal(inviteId, invite.GetProperty("inviteId").GetString());
        Assert.Equal(JsonValueKind.Null, invite.GetProperty("userId").ValueKind);
        Assert.Equal(JsonValueKind.Null, invite.GetProperty("role").ValueKind);
        Assert.Equal(JsonValueKind.Null, invite.GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.Null, invite.GetProperty("joinedAt").ValueKind);
        Assert.True(invite.GetProperty("expiresAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddDays(6));
        Assert.NotEqual(JsonValueKind.Null, items[3].GetProperty("leftAt").ValueKind);
        Assert.DoesNotContain(items, i => i.GetProperty("email").GetString() is "old@x.com" or "used@x.com");
    }

    [Fact]
    public async Task ListMembers_ProvisionedFlag_TrueOnlyForScimLinkedMembership() // US-039-01
    {
        _db.Set<ScimUser>().Add(new ScimUser
        {
            Id = Guid.NewGuid(),
            OrganizationId = _orgId,
            UserName = "orgm-member@x.com",
            Active = true,
            AppUserId = _memberId,
            Ownership = ScimOwnership.Linked,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        var items = (await JsonOf(await ListMembers(_adminId))).GetProperty("items").EnumerateArray().ToList();

        Assert.False(items.Single(i => i.GetProperty("email").GetString() == "orgm-admin@x.com").GetProperty("provisioned").GetBoolean());
        Assert.True(items.Single(i => i.GetProperty("email").GetString() == "orgm-member@x.com").GetProperty("provisioned").GetBoolean());
    }

    [Fact]
    public async Task ListMembers_InviteSentFromAnotherBrowser_IsListed() // AC2
    {
        Assert.Equal(HttpStatusCode.OK, (await Invite(_adminId, "remote@x.com")).StatusCode);
        using var other = _factory!.CreateClient();

        var items = (await JsonOf(await ListMembers(_adminId, other))).GetProperty("items").EnumerateArray().ToList();

        var row = Assert.Single(items, i => i.GetProperty("email").GetString() == "remote@x.com");
        Assert.Equal("invited", row.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ListMembers_ByMember_403_ByOutsider_404_Unauthenticated_401() // AC3, AC4
    {
        var member = await ListMembers(_memberId);
        var outsider = await ListMembers(_outsiderId);
        var guest = await ListMembers(null);

        Assert.Equal(HttpStatusCode.Forbidden, member.StatusCode);
        Assert.Equal(ProblemCodes.Forbidden, await CodeOf(member));
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        Assert.Equal(ProblemCodes.NotFound, await CodeOf(outsider));
        Assert.Equal(HttpStatusCode.Unauthorized, guest.StatusCode);
        Assert.Equal("UNAUTHENTICATED", await CodeOf(guest));
    }

    [Fact]
    public async Task ListMembers_AfterRoleChangeAndRemove_ReflectsIt() // refresh, server half
    {
        var patched = await _client!.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _adminId, "{\"role\":\"orgAdmin\"}"));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        var afterRole = (await JsonOf(await ListMembers(_adminId))).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("email").GetString() == "orgm-member@x.com");
        Assert.Equal("orgAdmin", afterRole.GetProperty("role").GetString());

        var removed = await _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _adminId));
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var afterRemove = (await JsonOf(await ListMembers(_adminId))).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("email").GetString() == "orgm-member@x.com");
        Assert.Equal("left", afterRemove.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, afterRemove.GetProperty("leftAt").ValueKind);
    }

    [Fact]
    public async Task ListMyOrgs_AdminAndMember_SeeOrgWithRole_OutsiderEmpty_Guest401() // AC1 server half, AC4
    {
        var admin = await ListMine(_adminId);
        var member = await ListMine(_memberId);
        var outsider = await ListMine(_outsiderId);
        var guest = await ListMine(null);

        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        var items = (await JsonOf(admin)).GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(_orgId.ToString("N").ToLowerInvariant(), items[0].GetProperty("id").GetString());
        Assert.Equal("acme-members", items[0].GetProperty("slug").GetString());
        Assert.Equal("Acme", items[0].GetProperty("name").GetString());
        Assert.Equal("westeurope", items[0].GetProperty("region").GetString());
        Assert.Equal("business", items[0].GetProperty("plan").GetString());
        Assert.Equal("orgAdmin", items[0].GetProperty("role").GetString());
        Assert.Equal("member", (await JsonOf(member)).GetProperty("items")[0].GetProperty("role").GetString());
        Assert.Equal(0, (await JsonOf(outsider)).GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.Unauthorized, guest.StatusCode);
        Assert.Equal("UNAUTHENTICATED", await CodeOf(guest));
    }

    [Fact]
    public async Task ListMyOrgs_AfterAccept_Listed_AfterRemove_NotListed() // AC2 server half, AC3
    {
        Assert.Equal(HttpStatusCode.OK, (await Invite(_adminId, "orgm-invitee@x.com")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Accept(_inviteeId, PublishedToken())).StatusCode);

        var joined = (await JsonOf(await ListMine(_inviteeId))).GetProperty("items");
        Assert.Equal(1, joined.GetArrayLength());
        Assert.Equal(_orgId.ToString("N").ToLowerInvariant(), joined[0].GetProperty("id").GetString());
        Assert.Equal("member", joined[0].GetProperty("role").GetString());

        var removed = await _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_inviteeId}", _adminId));
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);

        Assert.Equal(0, (await JsonOf(await ListMine(_inviteeId))).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task ListMyOrgs_PrimaryOrgFirst_ThenByName() // D3
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var zulu = new Organization { Id = Guid.NewGuid(), Slug = "zulu-members", Name = "Zulu", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(zulu);
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = zulu.Id, AppUserId = _memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        await _db.Set<AppUser>().Where(u => u.Id == _memberId).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryOrgId, zulu.Id));

        var primaryFirst = (await JsonOf(await ListMine(_memberId))).GetProperty("items");
        Assert.Equal(["Zulu", "Acme"], primaryFirst.EnumerateArray().Select(i => i.GetProperty("name").GetString()!).ToArray());

        await _db.Set<AppUser>().Where(u => u.Id == _memberId).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryOrgId, (Guid?)null));

        var byName = (await JsonOf(await ListMine(_memberId))).GetProperty("items");
        Assert.Equal(["Acme", "Zulu"], byName.EnumerateArray().Select(i => i.GetProperty("name").GetString()!).ToArray());
    }

    [Fact]
    public async Task Admin_Invites_TokenRowAuditRowAndEventWritten() // AC-040-2, 1A, D-42
    {
        var response = await Invite(_adminId, "invitee-new@x.com, orgm-invitee@x.com");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(2, body.GetProperty("invites").GetArrayLength());

        var token = PublishedToken();
        var row = await _db.Set<AuthToken>().AsNoTracking().SingleAsync(t => t.TokenHash == Hash(token));
        Assert.Equal(AuthToken.OrgInvitePurpose, row.Purpose);
        Assert.Equal(_orgId, row.OrganizationId);
        Assert.Null(row.RedeemedAtUtc);
        Assert.InRange(row.ExpiresAtUtc, DateTime.UtcNow.AddDays(7).AddMinutes(-1), DateTime.UtcNow.AddDays(7).AddMinutes(1));
        Assert.Equal(2, _factory!.Publisher.Published.Count(e => e.Type == EventType.OrgMemberInvited));
        Assert.Equal(2, await AuditCount(OrgAuditEntry.MemberInvitedAction));
        Assert.DoesNotContain(await _db.Set<AuthToken>().AsNoTracking().Select(t => t.TokenHash).ToListAsync(), h => h == token);
    }

    [Fact]
    public async Task InvitingYourself_400_SelfInvite_NothingWritten() // story EC: self-invite
    {
        var response = await Invite(_adminId, "orgm-admin@x.com");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SELF_INVITE", await CodeOf(response));
        Assert.Empty(_factory!.Publisher.Published);
        Assert.Equal(0, await AuditCount(OrgAuditEntry.MemberInvitedAction));
    }

    [Fact]
    public async Task Invite_ExistingMember_IsReported_NoNewToken()
    {
        var response = await Invite(_adminId, "orgm-member@x.com");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(0, body.GetProperty("invites").GetArrayLength());
        Assert.Equal("orgm-member@x.com", body.GetProperty("alreadyMembers")[0].GetString());
        Assert.Empty(_factory!.Publisher.Published);
    }

    [Fact]
    public async Task Invite_ByMember_403_ByOutsider_404_Unauthenticated_401()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Invite(_memberId, "a@x.com")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Invite(_outsiderId, "a@x.com")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Invite(null, "a@x.com")).StatusCode);
        Assert.Empty(_factory!.Publisher.Published);
    }

    [Fact]
    public async Task Accept_JoinsAsMember_SetsPrimaryOrgId_ThenReplay_409() // AC-040-2, story EC: double accept
    {
        await Invite(_adminId, "orgm-invitee@x.com");
        var token = PublishedToken();

        var ok = await Accept(_inviteeId, token);

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await JsonOf(ok);
        Assert.Equal("member", body.GetProperty("role").GetString());
        var member = await _db.Set<OrgMember>().AsNoTracking().SingleAsync(m => m.OrganizationId == _orgId && m.AppUserId == _inviteeId);
        Assert.Equal(OrgMemberRole.Member, member.Role);
        Assert.NotNull(member.JoinedAtUtc);
        Assert.Null(member.LeftAtUtc);
        Assert.Equal(1, await AuditCount(OrgAuditEntry.MemberJoinedAction));
        Assert.Equal(_orgId, (await _db.Set<AppUser>().AsNoTracking().SingleAsync(u => u.Id == _inviteeId)).PrimaryOrgId);

        var replay = await Accept(_inviteeId, token);

        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Equal("INVITE_REDEEMED", await CodeOf(replay));
    }

    [Fact]
    public async Task Accept_UserAlreadyInOtherOrg_KeepsPrimaryOrgId() // EC-040-1
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var other = new Organization { Id = Guid.NewGuid(), Slug = "acme-other", Name = "Other", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(other);
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = other.Id, AppUserId = _inviteeId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        await _db.Set<AppUser>().Where(u => u.Id == _inviteeId).ExecuteUpdateAsync(u => u.SetProperty(x => x.PrimaryOrgId, other.Id));
        await Invite(_adminId, "orgm-invitee@x.com");

        var ok = await Accept(_inviteeId, PublishedToken());

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(other.Id, (await _db.Set<AppUser>().AsNoTracking().SingleAsync(u => u.Id == _inviteeId)).PrimaryOrgId);
        Assert.Equal(1, await _db.Set<OrgMember>().CountAsync(m => m.OrganizationId == _orgId && m.AppUserId == _inviteeId && m.LeftAtUtc == null));
    }

    [Fact]
    public async Task Invite_Twice_ClosesFirstToken_OneOpenRemains() // "re-invite is one click"
    {
        await Invite(_adminId, "orgm-invitee@x.com");
        var first = PublishedToken();
        await Invite(_adminId, "orgm-invitee@x.com");
        var second = PublishedToken();

        Assert.NotEqual(first, second);
        var rows = await _db.Set<AuthToken>().AsNoTracking().Where(t => t.OrganizationId == _orgId && t.Purpose == AuthToken.OrgInvitePurpose && t.Email == "orgm-invitee@x.com").ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.NotNull(rows.Single(t => t.TokenHash == Hash(first)).RedeemedAtUtc);
        Assert.Single(rows, t => t.RedeemedAtUtc == null);
        Assert.Null(rows.Single(t => t.TokenHash == Hash(second)).RedeemedAtUtc);
    }

    [Fact]
    public async Task Remove_CancelsPendingInviteInSameTransaction() // story EC: invite in flight
    {
        var tokenId = Guid.NewGuid();
        _db.Set<AuthToken>().Add(new AuthToken
        {
            Id = tokenId,
            Email = "orgm-member@x.com",
            TokenHash = Hash("pending-invite"),
            Purpose = AuthToken.OrgInvitePurpose,
            OrganizationId = _orgId,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(3),
            CreatedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        var response = await _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _adminId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull((await _db.Set<AuthToken>().AsNoTracking().SingleAsync(t => t.Id == tokenId)).RedeemedAtUtc);
        var audit = await _db.Set<OrgAuditEntry>().AsNoTracking().SingleAsync(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.MemberRemovedAction);
        Assert.Contains("\"cancelledInvites\":1", audit.DetailsJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accept_WithAnotherAccount_403_AndStaysOpen() // US-040-02: invite is bound to its address
    {
        await Invite(_adminId, "orgm-invitee@x.com");
        var token = PublishedToken();

        var response = await Accept(_outsiderId, token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var row = await _db.Set<AuthToken>().AsNoTracking().SingleAsync(t => t.TokenHash == Hash(token));
        Assert.Null(row.RedeemedAtUtc);
        Assert.Equal(0, await _db.Set<OrgMember>().CountAsync(m => m.AppUserId == _outsiderId));
    }

    [Fact]
    public async Task Accept_Expired_Or_Unknown_410()
    {
        await Invite(_adminId, "orgm-invitee@x.com");
        var token = PublishedToken();
        await _db.Set<AuthToken>().Where(t => t.TokenHash == Hash(token)).ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));

        var expired = await Accept(_inviteeId, token);
        var unknown = await Accept(_inviteeId, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        Assert.Equal(HttpStatusCode.Gone, expired.StatusCode);
        Assert.Equal(HttpStatusCode.Gone, unknown.StatusCode);
        Assert.Equal("LINK_EXPIRED", await CodeOf(expired));
    }

    [Fact]
    public async Task MagicLinkRedeem_WithInviteToken_410() // D13: an invite token never signs anyone in
    {
        await Invite(_adminId, "orgm-invitee@x.com");
        var token = PublishedToken();

        var response = await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/auth/magic-link/redeem", null, JsonSerializer.Serialize(new { token })));

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        var row = await _db.Set<AuthToken>().AsNoTracking().SingleAsync(t => t.TokenHash == Hash(token));
        Assert.Null(row.RedeemedAtUtc);
    }

    [Fact]
    public async Task ChangeRole_PromotesAndDemotes_LastAdminProtected() // US-040-02 AC: role change audited, EC-040-2
    {
        var promote = await _client!.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _adminId, """{"role":"orgAdmin"}"""));

        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        Assert.Equal("orgAdmin", (await JsonOf(promote)).GetProperty("role").GetString());
        Assert.Equal(1, await AuditCount(OrgAuditEntry.MemberRoleChangedAction));

        var demoteSelf = await _client.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/members/{_adminId}", _adminId, """{"role":"member"}"""));
        Assert.Equal(HttpStatusCode.OK, demoteSelf.StatusCode);

        var last = await _client.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _memberId, """{"role":"member"}"""));

        Assert.Equal(HttpStatusCode.Conflict, last.StatusCode);
        Assert.Equal("ORG_LAST_ADMIN", await CodeOf(last));
        Assert.Equal(OrgMemberRole.OrgAdmin, (await _db.Set<OrgMember>().AsNoTracking().SingleAsync(m => m.AppUserId == _memberId)).Role);
    }

    [Fact]
    public async Task ChangeRole_BadRole_400_NonAdmin_403_Unauthenticated_401()
    {
        var bad = await _client!.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _adminId, """{"role":"owner"}"""));
        var forbidden = await _client.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _memberId, """{"role":"orgAdmin"}"""));
        var anon = await _client.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/members/{_memberId}", null, """{"role":"member"}"""));

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anon.StatusCode);
    }

    [Fact]
    public async Task Remove_SetsLeftAt_CancelsOpenInvites_PersonalTransferKeepsOwner() // AC-040-4, 2A
    {
        var transferId = Guid.NewGuid();
        _db.Set<Transfer>().Add(new Transfer
        {
            Id = transferId,
            LinkId = "ORGMEMBR",
            Status = 1,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1),
            MaxDownloads = 5,
            SenderName = "Member",
            OwnerAppUserId = _memberId,
            TotalBytes = 0,
            FileCount = 0,
            CreatedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        var response = await _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _adminId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await JsonOf(response)).GetProperty("reHomedTransfers").GetInt32());
        var member = await _db.Set<OrgMember>().AsNoTracking().SingleAsync(m => m.AppUserId == _memberId);
        Assert.NotNull(member.LeftAtUtc);
        var transfer = await _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.Id == transferId);
        Assert.Equal(_memberId, transfer.OwnerAppUserId);
        Assert.Equal(1, await AuditCount(OrgAuditEntry.MemberRemovedAction));
    }

    [Fact]
    public async Task Remove_OrgAttributedTransfer_NotReHomed_CountZero() // D8 / ADR-023: the WorkspaceId column is not a re-home filter
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var workspace = new Workspace { Id = Guid.NewGuid(), OrganizationId = _orgId, Name = Workspace.GeneralName, PlanId = planId, Status = Workspace.ActiveStatus, CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Workspace>().Add(workspace);
        await _db.SaveChangesAsync();
        var transferId = Guid.NewGuid();
        _db.Set<Transfer>().Add(new Transfer
        {
            Id = transferId,
            LinkId = "ORGATTR1",
            Status = 1,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1),
            MaxDownloads = 5,
            SenderName = "Member",
            OwnerAppUserId = _memberId,
            WorkspaceId = workspace.Id,
            TotalBytes = 0,
            FileCount = 0,
            CreatedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        var response = await _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_memberId}", _adminId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await JsonOf(response)).GetProperty("reHomedTransfers").GetInt32());
        var transfer = await _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.Id == transferId);
        Assert.Equal(_memberId, transfer.OwnerAppUserId);
        Assert.Equal(workspace.Id, transfer.WorkspaceId);
    }

    [Fact]
    public async Task Remove_LastAdmin_409_NonAdmin_403_Unknown_404()
    {
        var last = await _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_adminId}", _adminId));
        var forbidden = await _client.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_adminId}", _memberId));
        var unknown = await _client.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{Guid.NewGuid()}", _adminId));

        Assert.Equal(HttpStatusCode.Conflict, last.StatusCode);
        Assert.Equal("ORG_LAST_ADMIN", await CodeOf(last));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Null((await _db.Set<OrgMember>().AsNoTracking().SingleAsync(m => m.AppUserId == _adminId)).LeftAtUtc);
    }

    [Fact]
    public async Task Remove_Unauthenticated_401()
    {
        var response = await _client!.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_memberId}", null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task EachMutation_WritesExactlyOneAuditRow() // audit row in the same transaction
    {
        await Invite(_adminId, "orgm-invitee@x.com");
        Assert.Equal(1, await _db.Set<OrgAuditEntry>().CountAsync(a => a.OrganizationId == _orgId));
        await Accept(_inviteeId, PublishedToken());
        Assert.Equal(2, await _db.Set<OrgAuditEntry>().CountAsync(a => a.OrganizationId == _orgId));
        await _client!.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{_orgId}/members/{_inviteeId}", _adminId, """{"role":"orgAdmin"}"""));
        Assert.Equal(3, await _db.Set<OrgAuditEntry>().CountAsync(a => a.OrganizationId == _orgId));
        await _client.SendAsync(Req(HttpMethod.Delete, $"/api/v1/orgs/{_orgId}/members/{_inviteeId}", _adminId));
        Assert.Equal(4, await _db.Set<OrgAuditEntry>().CountAsync(a => a.OrganizationId == _orgId));
    }

    [Fact]
    public async Task Accept_Unauthenticated_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Accept(null, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))).StatusCode);
    }

    [Fact]
    public async Task ExpiryStore_ClosesOnlyEndedInvites_AndClaimsTheWindowOnce() // D-42, TA-6.1
    {
        await Invite(_adminId, "ended@x.com, open@x.com");
        var tokens = _factory!.Publisher.Published.Where(e => e.Type == EventType.OrgMemberInvited)
            .Select(e => JsonSerializer.SerializeToElement(e.Payload).GetProperty("token").GetString()!).ToList();
        await _db.Set<AuthToken>().Where(t => t.TokenHash == Hash(tokens[0])).ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAtUtc, DateTime.UtcNow.AddDays(-1)));
        var store = new OrgInviteExpiryStore(new Factory(_sql.GetConnectionString()), TimeProvider.System);
        var window = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(await store.TryClaimAsync(window, window.AddMinutes(10), CancellationToken.None));
        Assert.False(await store.TryClaimAsync(window, window.AddMinutes(10), CancellationToken.None));
        Assert.Equal(1, await store.CloseExpiredAsync(DateTime.UtcNow, CancellationToken.None));
        Assert.Equal(0, await store.CloseExpiredAsync(DateTime.UtcNow, CancellationToken.None));
        await store.CompleteClaimAsync(window, CancellationToken.None);

        Assert.NotNull((await _db.Set<AuthToken>().AsNoTracking().SingleAsync(t => t.TokenHash == Hash(tokens[0]))).RedeemedAtUtc);
        Assert.Null((await _db.Set<AuthToken>().AsNoTracking().SingleAsync(t => t.TokenHash == Hash(tokens[1]))).RedeemedAtUtc);
        Assert.NotNull((await _db.Set<JobRun>().AsNoTracking().SingleAsync(j => j.JobKey == OrgInvite.ExpireJobKey)).FinishedAtUtc);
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
