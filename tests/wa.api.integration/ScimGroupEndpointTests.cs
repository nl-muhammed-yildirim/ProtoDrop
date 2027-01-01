using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using wa.domain;
using wa.domain.Scim;

namespace wa.api.integration;

/// <summary>US-039-02 (AC-039-4, FR-039-5, FR-039-6, EC-039-5): the SCIM Groups routes over a real host, SQL and bearer filter.</summary>
public class ScimGroupEndpointTests : ScimIntegrationBase
{
    private static readonly HttpMethod Patch = new("PATCH");

    private int GroupEvents()
    {
        lock (Host.Publisher.Published) return Host.Publisher.Published.Count(e => e.Type == EventType.ScimGroupSynced);
    }

    private async Task<HashSet<Guid>> MembersOf(Guid groupId)
    {
        await using var db = Db();
        return (await db.Set<ScimGroupMember>().Where(m => m.ScimGroupId == groupId).Select(m => m.ScimUserId).ToListAsync()).ToHashSet();
    }

    private async Task<int> GroupAudits()
    {
        await using var db = Db();
        return await db.Set<OrgAuditEntry>().CountAsync(a => a.OrganizationId == OrgId && a.EntityType == OrgAuditEntry.ScimGroupEntityType);
    }

    [Fact]
    public async Task Post_WithMembers_Creates201_StoresMembers_EmitsOneEvent_WritesAudit()
    {
        var a = await CreateAsync("a@contoso.com");
        var b = await CreateAsync("b@contoso.com");

        var r = await ScimAsync(HttpMethod.Post, "/Groups", GroupBody("Engineering", a, b));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("application/scim+json", r.Content.Headers.ContentType!.MediaType);
        Assert.NotNull(r.Headers.Location);
        using var json = await JsonOf(r);
        Assert.Equal(GroupSchema, json.RootElement.GetProperty("schemas")[0].GetString());
        Assert.Equal("Engineering", json.RootElement.GetProperty("displayName").GetString());
        Assert.Equal(2, json.RootElement.GetProperty("members").GetArrayLength());
        var id = Guid.Parse(json.RootElement.GetProperty("id").GetString()!);
        Assert.Equal(new HashSet<Guid> { a, b }, await MembersOf(id));
        Assert.Equal(1, GroupEvents());
        await using var db = Db();
        var audit = await db.Set<OrgAuditEntry>().SingleAsync(a2 => a2.EntityType == OrgAuditEntry.ScimGroupEntityType);
        Assert.Equal("scim:acme-scim", audit.ActorEmail);
    }

    [Fact]
    public async Task Post_SameNameDifferentCase_Is409Uniqueness()
    {
        await CreateGroupAsync("Engineering");

        var r = await ScimAsync(HttpMethod.Post, "/Groups", GroupBody("ENGINEERING"));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("application/scim+json", r.Content.Headers.ContentType!.MediaType);
        using var json = await JsonOf(r);
        Assert.Equal("uniqueness", json.RootElement.GetProperty("scimType").GetString());
    }

    [Fact]
    public async Task Post_ZeroMembers_IsAccepted()
    {
        var id = await CreateGroupAsync("Empty");

        Assert.Empty(await MembersOf(id));
    }

    [Fact]
    public async Task List_UnmatchedFilter_Is200WithZeroResults_AndExcludedAttributesDropsMembers()
    {
        var a = await CreateAsync("a@contoso.com");
        await CreateGroupAsync("Engineering", [a]);

        var none = await ScimAsync(HttpMethod.Get, "/Groups?filter=" + Uri.EscapeDataString("displayName eq \"Nope\""));
        Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        using (var json = await JsonOf(none))
            Assert.Equal(0, json.RootElement.GetProperty("totalResults").GetInt32());

        var hit = await ScimAsync(HttpMethod.Get, "/Groups?excludedAttributes=members&filter=" + Uri.EscapeDataString("displayName eq \"engineering\""));
        using var hitJson = await JsonOf(hit);
        Assert.Equal(1, hitJson.RootElement.GetProperty("totalResults").GetInt32());
        Assert.False(hitJson.RootElement.GetProperty("Resources")[0].TryGetProperty("members", out _));
    }

    [Fact]
    public async Task Patch_MultiOp_AppliesInOrder_OneEvent_AndIdenticalRepushIsSilent()
    {
        var a = await CreateAsync("a@contoso.com");
        var b = await CreateAsync("b@contoso.com");
        var c = await CreateAsync("c@contoso.com");
        var g = await CreateGroupAsync("Engineering", [a]);
        var before = GroupEvents();
        var body = PatchOps(
            $$"""{"op":"add","path":"members","value":[{"value":"{{b:D}}"},{"value":"{{c:D}}"}]}""",
            $$"""{"op":"remove","path":"members[value eq \"{{a:D}}\"]"}""",
            """{"op":"replace","path":"displayName","value":"Platform"}""");

        var r = await ScimAsync(Patch, $"/Groups/{g}", body);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(new HashSet<Guid> { b, c }, await MembersOf(g));
        Assert.Equal(before + 1, GroupEvents());
        var audits = await GroupAudits();

        var again = await ScimAsync(Patch, $"/Groups/{g}", PatchMembers("add", b, c));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(before + 1, GroupEvents());
        Assert.Equal(audits, await GroupAudits());
    }

    [Fact]
    public async Task Patch_RenameOnly_WritesAuditButNoEvent()
    {
        var g = await CreateGroupAsync("Engineering");
        var before = GroupEvents();
        var audits = await GroupAudits();

        var r = await ScimAsync(Patch, $"/Groups/{g}", PatchOps("""{"op":"replace","path":"displayName","value":"Platform"}"""));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(before, GroupEvents());
        Assert.Equal(audits + 1, await GroupAudits());
    }

    [Fact]
    public async Task Patch_UnknownOrOtherOrgMember_Is400InvalidValue_NothingWritten_SameMessage()
    {
        var a = await CreateAsync("a@contoso.com");
        var foreign = await CreateAsync("f@contoso.com", OtherSecret, "other-scim");
        var g = await CreateGroupAsync("Engineering", [a]);
        var before = GroupEvents();
        var audits = await GroupAudits();

        var other = await ScimAsync(Patch, $"/Groups/{g}", PatchMembers("add", foreign));
        var absent = await ScimAsync(Patch, $"/Groups/{g}", PatchMembers("add", Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, absent.StatusCode);
        using var o = await JsonOf(other);
        using var n = await JsonOf(absent);
        Assert.Equal("invalidValue", o.RootElement.GetProperty("scimType").GetString());
        Assert.Equal(o.RootElement.GetProperty("detail").GetString(), n.RootElement.GetProperty("detail").GetString());
        Assert.Equal(new HashSet<Guid> { a }, await MembersOf(g));
        Assert.Equal(before, GroupEvents());
        Assert.Equal(audits, await GroupAudits());
    }

    [Fact]
    public async Task OtherOrgSecret_CannotSeeGroup_404()
    {
        var g = await CreateGroupAsync("Engineering");

        var r = await ScimAsync(HttpMethod.Get, $"/Groups/{g}", null, OtherSecret, "other-scim");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Delete_Is204_ThenGet404_MembersGone_UsersUntouched()
    {
        var a = await CreateAsync("a@contoso.com");
        var g = await CreateGroupAsync("Engineering", [a]);
        await using var pre = Db();
        var members = await pre.Set<OrgMember>().CountAsync();
        var accounts = await pre.Set<AppUser>().CountAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await ScimAsync(HttpMethod.Delete, $"/Groups/{g}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await ScimAsync(HttpMethod.Get, $"/Groups/{g}")).StatusCode);
        Assert.Empty(await MembersOf(g));
        await using var db = Db();
        Assert.Equal(members, await db.Set<OrgMember>().CountAsync());
        Assert.Equal(accounts, await db.Set<AppUser>().CountAsync());
        Assert.True(await db.Set<ScimUser>().AnyAsync(u => u.Id == a));
        Assert.Equal(2, GroupEvents());
    }

    [Fact]
    public async Task UserDelete_CascadesMemberRows_GroupSurvives()
    {
        var a = await CreateAsync("a@contoso.com");
        var g = await CreateGroupAsync("Engineering", [a]);
        await using (var db = Db())
            await db.Set<ScimUser>().Where(u => u.Id == a).ExecuteDeleteAsync();

        Assert.Empty(await MembersOf(g));
        await using var check = Db();
        Assert.True(await check.Set<ScimGroup>().AnyAsync(x => x.Id == g));
    }

    [Fact]
    public async Task MemberRemoval_GrantsNothing_LastAdminKeepsMembership()
    {
        var a = await CreateAsync("a@contoso.com");
        var g = await CreateGroupAsync("Engineering", [a]);

        var r = await ScimAsync(Patch, $"/Groups/{g}", PatchMembers("remove", a));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = Db();
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == AdminId)).LeftAtUtc);
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == (db.Set<ScimUser>().Where(u => u.Id == a).Select(u => u.AppUserId).First()))).LeftAtUtc);
        Assert.True((await db.Set<ScimUser>().SingleAsync(u => u.Id == a)).Active);
    }

    [Fact]
    public async Task AdminIdpView_ShowsProvisionedGroupsAndMemberCount()
    {
        var a = await CreateAsync("a@contoso.com");
        await CreateGroupAsync("Engineering", [a]);
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/orgs/{OrgId}/idp");
        request.Headers.Add("Cookie", SessionCookie(AdminId));

        var r = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var json = await JsonOf(r);
        var scim = json.RootElement.GetProperty("scim");
        Assert.Equal(1, scim.GetProperty("provisionedGroups").GetInt32());
        Assert.Equal("Engineering", scim.GetProperty("groups")[0].GetProperty("name").GetString());
        Assert.Equal(1, scim.GetProperty("groups")[0].GetProperty("memberCount").GetInt32());
    }
}
