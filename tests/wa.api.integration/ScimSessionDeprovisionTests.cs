using System.Net;
using Microsoft.EntityFrameworkCore;
using wa.domain;

namespace wa.api.integration;

/// <summary>US-039-01: deprovisioned (Created) accounts have every session ended, including one minted in the race window; linked accounts keep sessions and lose only membership; repeat deactivate is idempotent.</summary>
public class ScimSessionDeprovisionTests : ScimIntegrationBase
{
    private Task<HttpResponseMessage> MeAsync(Guid userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.Add("Cookie", SessionCookie(userId));
        return Client.SendAsync(request);
    }

    [Fact]
    public async Task Patch_ActiveFalse_CreatedUser_SessionIsRefusedAfterwards()
    {
        var scimId = await CreateAsync("fresh@contoso.com");
        Guid userId;
        await using (var db = Db()) userId = (await db.Set<AppUser>().SingleAsync(u => u.Email == "fresh@contoso.com")).Id;
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(userId)).StatusCode);

        var r = await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(userId)).StatusCode);
    }

    [Fact]
    public async Task Patch_ActiveFalse_LinkedNonAdmin_SessionStays_MembershipEnds()
    {
        var userId = await SeedUserAsync("linked@contoso.com", password: "hash");
        var bystander = await SeedUserAsync("bystander@contoso.com", password: "hash");
        Seed.Set<OrgMember>().Add(new OrgMember { OrganizationId = OrgId, AppUserId = userId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        Seed.Set<OrgMember>().Add(new OrgMember { OrganizationId = OrgId, AppUserId = bystander, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await Seed.SaveChangesAsync();
        var scimId = await CreateAsync("linked@contoso.com");
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(userId)).StatusCode);

        var r = await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(userId)).StatusCode);
        await using (var db = Db())
        {
            Assert.Null((await db.Set<AppUser>().SingleAsync(u => u.Id == userId)).SessionsValidAfterUtc);
            Assert.NotNull((await db.Set<OrgMember>().SingleAsync(m => m.AppUserId == userId && m.OrganizationId == OrgId)).LeftAtUtc);
        }
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(bystander)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(AdminId)).StatusCode);
    }

    [Fact]
    public async Task Patch_ActiveFalse_Repeated_LeavesSessionEpochUnchanged()
    {
        var scimId = await CreateAsync("repeat@contoso.com");
        Guid userId;
        await using (var db0 = Db()) userId = (await db0.Set<AppUser>().SingleAsync(u => u.Email == "repeat@contoso.com")).Id;
        var first = await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        DateTime? epoch;
        await using (var db = Db()) epoch = (await db.Set<AppUser>().SingleAsync(u => u.Id == userId)).SessionsValidAfterUtc;
        Assert.NotNull(epoch);

        var second = await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));

        Assert.Equal(first.StatusCode, second.StatusCode);
        await using (var db = Db()) Assert.Equal(epoch, (await db.Set<AppUser>().SingleAsync(u => u.Id == userId)).SessionsValidAfterUtc);
    }

    [Fact]
    public async Task DeprovisionedRow_WithUnchangedEpoch_SessionIsStillRefused_RaceWindow()
    {
        // A session minted after the deprovision read but before its commit carries an issue time past any epoch the deprovision sets:
        // model it as a deprovisioned row whose epoch was never moved.
        var userId = await SeedUserAsync("raced@contoso.com");
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(userId)).StatusCode);
        await using (var db = Db())
        {
            var user = await db.Set<AppUser>().SingleAsync(u => u.Id == userId);
            user.DeprovisionedAtUtc = DateTime.UtcNow;
            Assert.Null(user.SessionsValidAfterUtc);
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(userId)).StatusCode);
    }
}
