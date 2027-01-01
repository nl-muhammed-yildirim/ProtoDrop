using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using wa.domain;
using wa.domain.Scim;
using wa.domain.ValueObjects;

namespace wa.api.integration;

/// <summary>US-039-01 (AC-039-1, AC-039-2, AC-039-5, EC-039-1, EC-039-2, EC-039-4): the SCIM Users routes over a real host, SQL and bearer filter.</summary>
public class ScimUserEndpointTests : ScimIntegrationBase
{
    [Fact]
    public async Task Post_NewUser_Creates201_AccountMemberEventAndSyncStamp()
    {
        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("Ada@Contoso.com"));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("application/scim+json", r.Content.Headers.ContentType!.MediaType);
        Assert.NotNull(r.Headers.Location);
        using var json = await JsonOf(r);
        Assert.Equal(UserSchema, json.RootElement.GetProperty("schemas")[0].GetString());
        Assert.Equal("Ada@Contoso.com", json.RootElement.GetProperty("userName").GetString());
        Assert.True(json.RootElement.GetProperty("active").GetBoolean());

        await using var db = Db();
        var user = await db.Set<AppUser>().SingleAsync(u => u.Email == "ada@contoso.com");
        Assert.Equal(ProvisioningSource.Scim, user.ProvisioningSource);
        Assert.False(user.EmailConfirmed);
        Assert.Null(user.PasswordHash);
        Assert.Null(user.DeprovisionedAtUtc);
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == user.Id)).LeftAtUtc);
        Assert.Equal(ScimOwnership.Created, (await db.Set<ScimUser>().SingleAsync(s => s.OrganizationId == OrgId)).Ownership);
        Assert.Single(Host.Publisher.Published, e => e.Type == EventType.ScimUserSynced);
        Assert.NotNull((await db.Set<Organization>().SingleAsync(o => o.Id == OrgId)).ScimLastSyncAtUtc);
        Assert.NotEqual(0, await db.Set<OrgAuditEntry>().CountAsync(a => a.OrganizationId == OrgId && a.Action == OrgAuditEntry.ScimUserSyncedAction && a.ActorEmail == "scim:acme-scim"));
    }

    [Fact]
    public async Task Post_SameUserNameOtherCase_Is409Uniqueness_NoSecondEvent()
    {
        await CreateAsync("ada@contoso.com");
        var events = Host.Publisher.Published.Count;

        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("ADA@contoso.com"));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        using var json = await JsonOf(r);
        Assert.Equal("uniqueness", json.RootElement.GetProperty("scimType").GetString());
        Assert.Equal(events, Host.Publisher.Published.Count);
    }

    [Fact]
    public async Task Post_MissingUserName_Is400InvalidValue_NothingCreated()
    {
        var r = await ScimAsync(HttpMethod.Post, "/Users", $$"""{"schemas":["{{UserSchema}}"],"displayName":"x"}""");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        using var json = await JsonOf(r);
        Assert.Equal("invalidValue", json.RootElement.GetProperty("scimType").GetString());
        await using var db = Db();
        Assert.Equal(0, await db.Set<ScimUser>().CountAsync());
    }

    [Fact]
    public async Task Post_BrokenJson_Is400InvalidSyntax()
    {
        var r = await ScimAsync(HttpMethod.Post, "/Users", "{not json");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        using var json = await JsonOf(r);
        Assert.Equal("invalidSyntax", json.RootElement.GetProperty("scimType").GetString());
    }

    [Fact]
    public async Task List_PagesFiltersAndEmptyResult()
    {
        foreach (var n in new[] { "a@contoso.com", "b@contoso.com", "c@contoso.com" }) await CreateAsync(n);

        using (var page1 = await JsonOf(await ScimAsync(HttpMethod.Get, "/Users?count=2")))
        {
            Assert.Equal(3, page1.RootElement.GetProperty("totalResults").GetInt32());
            Assert.Equal(2, page1.RootElement.GetProperty("Resources").GetArrayLength());
        }

        using (var page2 = await JsonOf(await ScimAsync(HttpMethod.Get, "/Users?startIndex=3&count=2")))
            Assert.Single(page2.RootElement.GetProperty("Resources").EnumerateArray());

        using (var hit = await JsonOf(await ScimAsync(HttpMethod.Get, "/Users?filter=" + Uri.EscapeDataString("userName eq \"B@contoso.com\""))))
            Assert.Equal(1, hit.RootElement.GetProperty("totalResults").GetInt32());

        var none = await ScimAsync(HttpMethod.Get, "/Users?filter=" + Uri.EscapeDataString("userName eq \"nobody@contoso.com\""));
        Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        using (var noneJson = await JsonOf(none))
            Assert.Equal(0, noneJson.RootElement.GetProperty("Resources").GetArrayLength());

        var bad = await ScimAsync(HttpMethod.Get, "/Users?filter=" + Uri.EscapeDataString("displayName co \"x\""));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        using var badJson = await JsonOf(bad);
        Assert.Equal("invalidFilter", badJson.RootElement.GetProperty("scimType").GetString());
    }

    [Fact]
    public async Task Patch_ActiveFalse_Deprovisions_GetStillReturnsUser()
    {
        var id = await CreateAsync("ada@contoso.com");

        var r = await ScimAsync(HttpMethod.Patch, $"/Users/{id}", PatchActive(false));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = Db();
        var user = await db.Set<AppUser>().SingleAsync(u => u.Email == "ada@contoso.com");
        Assert.NotNull(user.DeprovisionedAtUtc);
        Assert.Null(user.DeletedAtUtc);
        Assert.NotNull(user.SessionsValidAfterUtc);
        Assert.NotNull((await db.Set<OrgMember>().SingleAsync(m => m.AppUserId == user.Id && m.OrganizationId == OrgId)).LeftAtUtc);
        using var get = await JsonOf(await ScimAsync(HttpMethod.Get, $"/Users/{id}"));
        Assert.False(get.RootElement.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task Patch_NoChange_EmitsNoSecondEvent()
    {
        var id = await CreateAsync("ada@contoso.com");
        var events = Host.Publisher.Published.Count;

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{id}", PatchActive(true))).StatusCode);

        Assert.Equal(events, Host.Publisher.Published.Count);
    }

    [Fact]
    public async Task Delete_Is204_ThenGet404_AndPostRevivesSameAccount()
    {
        var id = await CreateAsync("ada@contoso.com");
        await using var before = Db();
        var accountId = (await before.Set<AppUser>().SingleAsync(u => u.Email == "ada@contoso.com")).Id;

        Assert.Equal(HttpStatusCode.NoContent, (await ScimAsync(HttpMethod.Delete, $"/Users/{id}")).StatusCode);
        var gone = await ScimAsync(HttpMethod.Get, $"/Users/{id}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        using (var json = await JsonOf(gone))
            Assert.Equal("noTarget", json.RootElement.GetProperty("scimType").GetString());

        await CreateAsync("ada@contoso.com");

        await using var db = Db();
        var user = await db.Set<AppUser>().SingleAsync(u => u.Email == "ada@contoso.com");
        Assert.Equal(accountId, user.Id);
        Assert.Null(user.DeletedAtUtc);
        Assert.Null(user.DeprovisionedAtUtc);
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.AppUserId == accountId && m.OrganizationId == OrgId)).LeftAtUtc);
        Assert.Equal(0, await db.Set<Erasure>().CountAsync());
    }

    [Fact]
    public async Task Post_ExistingLocalAccount_SameShape_AccountUntouched_PatchDoesNotDeprovision()
    {
        var localId = await SeedUserAsync("local@contoso.com", password: "hash");
        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("local@contoso.com", displayName: "Someone Else"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = await IdOf(r);

        await using (var db = Db())
        {
            var user = await db.Set<AppUser>().SingleAsync(u => u.Id == localId);
            Assert.Equal("Org User", user.DisplayName);
            Assert.Equal("hash", user.PasswordHash);
            Assert.Null(user.ExternalId);
            Assert.Null(user.ProvisioningSource);
            Assert.False(await db.Set<OrgMember>().AnyAsync(m => m.AppUserId == localId && m.OrganizationId == OrgId));
            Assert.Equal(ScimOwnership.Pending, (await db.Set<ScimUser>().SingleAsync()).Ownership);
        }

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{id}", PatchActive(false))).StatusCode);

        await using var after = Db();
        Assert.Null((await after.Set<AppUser>().SingleAsync(u => u.Id == localId)).DeprovisionedAtUtc);
    }

    [Fact]
    public async Task Post_ActiveMemberOfOrg_IsLinked_PatchEndsOnlyMembership()
    {
        var memberId = await SeedUserAsync("member@contoso.com", password: "hash");
        Seed.Set<OrgMember>().Add(new OrgMember { OrganizationId = OrgId, AppUserId = memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await Seed.SaveChangesAsync();
        var id = await CreateAsync("member@contoso.com");

        await using (var db = Db())
            Assert.Equal(ScimOwnership.Linked, (await db.Set<ScimUser>().SingleAsync()).Ownership);

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{id}", PatchActive(false))).StatusCode);

        await using var after = Db();
        var user = await after.Set<AppUser>().SingleAsync(u => u.Id == memberId);
        Assert.Null(user.DeprovisionedAtUtc);
        Assert.Null(user.SessionsValidAfterUtc); // a linked deactivation keeps the account's sessions (owner decision)
        Assert.NotNull((await after.Set<OrgMember>().SingleAsync(m => m.AppUserId == memberId && m.OrganizationId == OrgId)).LeftAtUtc);
    }

    [Fact]
    public async Task Post_ErasedAccount_IsPending_NotRevived()
    {
        var erasedId = await SeedUserAsync("gone@contoso.com");
        await Seed.Set<AppUser>().Where(u => u.Id == erasedId).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAtUtc, DateTime.UtcNow));

        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("gone@contoso.com"));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        await using var db = Db();
        Assert.Equal(ScimOwnership.Pending, (await db.Set<ScimUser>().SingleAsync()).Ownership);
        var user = await db.Set<AppUser>().SingleAsync(u => u.Id == erasedId);
        Assert.NotNull(user.DeletedAtUtc);
        Assert.False(await db.Set<OrgMember>().AnyAsync(m => m.AppUserId == erasedId && m.OrganizationId == OrgId));
    }

    [Fact]
    public async Task TwoOrgs_SameEmail_SeparateRows_AndCrossOrgAccessIsRefused()
    {
        var idA = await CreateAsync("ada@contoso.com");
        var idB = await CreateAsync("ada@contoso.com", OtherSecret, "other-scim");

        await using (var db = Db())
            Assert.Equal(2, await db.Set<ScimUser>().CountAsync(s => s.UserName == "ada@contoso.com"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await ScimAsync(HttpMethod.Get, "/Users", secret: OtherSecret)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ScimAsync(HttpMethod.Get, $"/Users/{idA}", secret: OtherSecret, slug: "other-scim")).StatusCode);
        using var list = await JsonOf(await ScimAsync(HttpMethod.Get, "/Users", secret: OtherSecret, slug: "other-scim"));
        Assert.DoesNotContain(list.RootElement.GetProperty("Resources").EnumerateArray(), x => x.GetProperty("id").GetString() == idA.ToString());
        Assert.Contains(list.RootElement.GetProperty("Resources").EnumerateArray(), x => x.GetProperty("id").GetString() == idB.ToString());
    }

    [Fact]
    public async Task NonGuidId_Is404WithScimBody()
    {
        var r = await ScimAsync(HttpMethod.Get, "/Users/not-a-guid");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        using var json = await JsonOf(r);
        Assert.Equal("urn:ietf:params:scim:api:messages:2.0:Error", json.RootElement.GetProperty("schemas")[0].GetString());
    }

    [Fact]
    public async Task Put_ReplacesFields()
    {
        var id = await CreateAsync("ada@contoso.com");

        var r = await ScimAsync(HttpMethod.Put, $"/Users/{id}", UserBody("ada@contoso.com", displayName: "Ada L."));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var json = await JsonOf(r);
        Assert.Equal("Ada L.", json.RootElement.GetProperty("displayName").GetString());
        await using var db = Db();
        Assert.Equal("Ada L.", (await db.Set<AppUser>().SingleAsync(u => u.Email == "ada@contoso.com")).DisplayName);
    }

    [Fact]
    public async Task Post_UserNameNotAnEmail_Is400InvalidValue_NoAccountCreated()
    {
        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("jdoe"));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        using var json = await JsonOf(r);
        Assert.Equal("invalidValue", json.RootElement.GetProperty("scimType").GetString());
        await using var db = Db();
        Assert.Equal(0, await db.Set<ScimUser>().CountAsync());
        Assert.False(await db.Set<AppUser>().AnyAsync(u => u.Email == "jdoe"));
    }

    [Fact]
    public async Task Put_UserNameToNonEmail_Is400InvalidValue_ResourceUnchanged()
    {
        var id = await CreateAsync("ada@contoso.com");

        var r = await ScimAsync(HttpMethod.Put, $"/Users/{id}", UserBody("jdoe"));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        await using var db = Db();
        Assert.Equal("ada@contoso.com", (await db.Set<ScimUser>().SingleAsync(s => s.Id == id)).UserName);
    }

    [Fact]
    public async Task Delete_AfterDeactivate_KeepsTransfersAsOwnerAttributedHistory() // AC-039-2
    {
        var id = await CreateAsync("ada@contoso.com");
        Guid accountId;
        await using (var read = Db()) accountId = (await read.Set<AppUser>().SingleAsync(u => u.Email == "ada@contoso.com")).Id;
        var transferId = Guid.NewGuid();
        Seed.Set<Transfer>().Add(new Transfer
        {
            Id = transferId,
            LinkId = LinkId.Mint().Value,
            Status = 1,
            OwnerAppUserId = accountId,
            SenderName = "Ada",
            TotalBytes = 512,
            FileCount = 1,
            MaxDownloads = 1,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(3),
            CreatedAtUtc = DateTime.UtcNow
        });
        await Seed.SaveChangesAsync();

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{id}", PatchActive(false))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ScimAsync(HttpMethod.Delete, $"/Users/{id}")).StatusCode);

        await using var db = Db();
        var transfer = await db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.Id == transferId);
        Assert.Equal(accountId, transfer.OwnerAppUserId);
        Assert.Equal(1, transfer.Status);
        Assert.Null((await db.Set<AppUser>().SingleAsync(u => u.Id == accountId)).DeletedAtUtc);
        Assert.Equal(0, await db.Set<Erasure>().CountAsync());
    }

    [Fact]
    public async Task Post_OldEmailAfterUserNameRename_Is409_NoSecondResourceForTheAccount()
    {
        var id = await CreateAsync("ada@contoso.com");
        var rename = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"userName","value":"ada.l@contoso.com"}]}""";
        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{id}", rename)).StatusCode);

        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("ada@contoso.com"));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        using var json = await JsonOf(r);
        Assert.Equal("uniqueness", json.RootElement.GetProperty("scimType").GetString());
        await using var db = Db();
        Assert.Equal(1, await db.Set<ScimUser>().CountAsync());
    }

    // A local account pushed before it joined: the resource is pending.
    private async Task<(Guid ScimId, Guid UserId)> PendingResourceAsync(bool active = true)
    {
        var userId = await SeedUserAsync("late@contoso.com", password: "hash");
        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("late@contoso.com", active));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var scimId = Guid.Parse(await IdOf(r));
        await using var db = Db();
        Assert.Equal(ScimOwnership.Pending, (await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId)).Ownership);
        return (scimId, userId);
    }

    private async Task JoinAsync(Guid userId)
    {
        Seed.Set<OrgMember>().Add(new OrgMember { OrganizationId = OrgId, AppUserId = userId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await Seed.SaveChangesAsync();
    }

    private async Task AssertMembershipEndedAsync(Guid userId)
    {
        await using var db = Db();
        Assert.NotNull((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == userId)).LeftAtUtc);
        Assert.Null((await db.Set<AppUser>().SingleAsync(u => u.Id == userId)).DeprovisionedAtUtc); // linked rules: the account stays
    }

    [Fact]
    public async Task InviteAccept_AttachesPendingResource_PatchThenEndsMembership()
    {
        var (scimId, userId) = await PendingResourceAsync();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        Seed.Set<AuthToken>().Add(new AuthToken { Id = Guid.NewGuid(), Email = "late@contoso.com", TokenHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))), Purpose = AuthToken.OrgInvitePurpose, OrganizationId = OrgId, ExpiresAtUtc = DateTime.UtcNow.AddDays(1), CreatedAtUtc = DateTime.UtcNow });
        await Seed.SaveChangesAsync();
        var accept = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orgs/invites/accept")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { token }), Encoding.UTF8, "application/json")
        };
        accept.Headers.Add("Cookie", SessionCookie(userId));

        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(accept)).StatusCode);

        await using (var db = Db())
        {
            var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
            Assert.Equal(userId, row.AppUserId);
            Assert.Equal(ScimOwnership.Linked, row.Ownership);
        }

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);
        await AssertMembershipEndedAsync(userId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the resource is already inactive: no stored value changes, the membership still has to end
    public async Task Patch_ActiveFalse_PendingResourceOfActiveMember_EndsMembership(bool pushedActive)
    {
        var (scimId, userId) = await PendingResourceAsync(pushedActive);
        await JoinAsync(userId);

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);

        await AssertMembershipEndedAsync(userId);
        await using var db = Db();
        Assert.Equal(ScimOwnership.Linked, (await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId)).Ownership);
    }

    [Fact]
    public async Task Delete_PendingResourceOfActiveMember_EndsMembership()
    {
        var (scimId, userId) = await PendingResourceAsync();
        await JoinAsync(userId);

        Assert.Equal(HttpStatusCode.NoContent, (await ScimAsync(HttpMethod.Delete, $"/Users/{scimId}")).StatusCode);

        await AssertMembershipEndedAsync(userId);
    }

    private async Task<(Guid ScimId, Guid TokenId, Guid OtherOrgTokenId)> LinkedMemberWithOpenInviteAsync()
    {
        var memberId = await SeedUserAsync("member@contoso.com", password: "hash");
        Seed.Set<OrgMember>().Add(new OrgMember { OrganizationId = OrgId, AppUserId = memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        var token = new AuthToken
        {
            Id = Guid.NewGuid(),
            Email = "member@contoso.com",
            TokenHash = Guid.NewGuid().ToString("N"),
            Purpose = AuthToken.OrgInvitePurpose,
            OrganizationId = OrgId,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(3),
            CreatedAtUtc = DateTime.UtcNow
        };
        var otherOrgToken = new AuthToken
        {
            Id = Guid.NewGuid(),
            Email = "member@contoso.com",
            TokenHash = Guid.NewGuid().ToString("N"),
            Purpose = AuthToken.OrgInvitePurpose,
            OrganizationId = OtherOrgId,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(3),
            CreatedAtUtc = DateTime.UtcNow
        };
        Seed.Set<AuthToken>().AddRange(token, otherOrgToken);
        await Seed.SaveChangesAsync();
        return (await CreateAsync("member@contoso.com"), token.Id, otherOrgToken.Id);
    }

    [Fact]
    public async Task Patch_DeactivateLinkedMember_BurnsOpenInvitesOfThatAddress()
    {
        var (scimId, tokenId, otherOrgTokenId) = await LinkedMemberWithOpenInviteAsync();

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);

        await using var db = Db();
        Assert.NotNull((await db.Set<AuthToken>().SingleAsync(t => t.Id == tokenId)).RedeemedAtUtc);
        Assert.Null((await db.Set<AuthToken>().SingleAsync(t => t.Id == otherOrgTokenId)).RedeemedAtUtc);
    }

    [Fact]
    public async Task Delete_LinkedMember_BurnsOpenInvitesOfThatAddress()
    {
        var (scimId, tokenId, otherOrgTokenId) = await LinkedMemberWithOpenInviteAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await ScimAsync(HttpMethod.Delete, $"/Users/{scimId}")).StatusCode);

        await using var db = Db();
        Assert.NotNull((await db.Set<AuthToken>().SingleAsync(t => t.Id == tokenId)).RedeemedAtUtc);
        Assert.Null((await db.Set<AuthToken>().SingleAsync(t => t.Id == otherOrgTokenId)).RedeemedAtUtc);
    }

    [Fact]
    public async Task Post_UserNameOfAccountScimLinkedInOtherOrg_Is201_RenameConflictIsSameOrgOnly()
    {
        var accountId = await SeedUserAsync("shared@contoso.com", password: "hash");
        Seed.Set<ScimUser>().Add(new ScimUser
        {
            Id = Guid.NewGuid(),
            OrganizationId = OtherOrgId,
            UserName = "renamed-away@contoso.com",
            Active = true,
            AppUserId = accountId,
            Ownership = ScimOwnership.Linked,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await Seed.SaveChangesAsync();

        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("shared@contoso.com"));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        await using var db = Db();
        Assert.Equal(1, await db.Set<ScimUser>().CountAsync(s => s.OrganizationId == OrgId && s.UserName == "shared@contoso.com"));
    }
}
