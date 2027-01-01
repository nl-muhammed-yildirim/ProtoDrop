using System.Net;
using Microsoft.EntityFrameworkCore;
using wa.domain;
using wa.domain.Scim;

namespace wa.api.integration;

/// <summary>US-039-01 (owner decision): SCIM never ends the membership of the organization's last active OrgAdmin (409, nothing changed).</summary>
public class ScimLastAdminTests : ScimIntegrationBase
{
    [Fact]
    public async Task Patch_ActiveFalse_SoleLinkedAdmin_Is409_MemberAndAccountUntouched()
    {
        var (adminId, scimId) = await LinkedAsync("boss@contoso.com", OrgMemberRole.OrgAdmin, retireSeedAdmin: true);

        var r = await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        await AssertUntouchedAsync(adminId, scimId);
    }

    [Fact]
    public async Task Delete_SoleLinkedAdmin_Is409_RowUnchanged()
    {
        var (adminId, scimId) = await LinkedAsync("boss@contoso.com", OrgMemberRole.OrgAdmin, retireSeedAdmin: true);

        var r = await ScimAsync(HttpMethod.Delete, $"/Users/{scimId}");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        await AssertUntouchedAsync(adminId, scimId);
    }

    [Fact]
    public async Task Patch_ActiveFalse_LinkedAdmin_WithSecondActiveAdmin_Succeeds()
    {
        var (adminId, scimId) = await LinkedAsync("boss@contoso.com", OrgMemberRole.OrgAdmin, retireSeedAdmin: false);

        var r = await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = Db();
        Assert.NotNull((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == adminId)).LeftAtUtc);
    }

    [Fact]
    public async Task Patch_ActiveFalse_LinkedNonAdmin_IsUnaffected()
    {
        var (userId, scimId) = await LinkedAsync("plain@contoso.com", OrgMemberRole.Member, retireSeedAdmin: true);

        var r = await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = Db();
        Assert.NotNull((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == userId)).LeftAtUtc);
    }

    [Fact]
    public async Task Patch_ActiveFalse_BothAdminsAtOnce_OneIs409_OneAdminStays()
    {
        var (_, first) = await LinkedAsync("boss@contoso.com", OrgMemberRole.OrgAdmin, retireSeedAdmin: true);
        var (_, second) = await LinkedAsync("chief@contoso.com", OrgMemberRole.OrgAdmin, retireSeedAdmin: false);
        await using var holder = Db();
        await using var tx = await holder.Database.BeginTransactionAsync();
        // Both requests are held at the admin-row lock, then released together.
        await holder.Database.ExecuteSqlRawAsync("SELECT 1 FROM [OrgMember] WITH (UPDLOCK, ROWLOCK) WHERE [OrganizationId] = {0} AND [LeftAtUtc] IS NULL", OrgId);

        var a = ScimAsync(HttpMethod.Patch, $"/Users/{first}", PatchActive(false));
        var b = ScimAsync(HttpMethod.Patch, $"/Users/{second}", PatchActive(false));
        await Task.Delay(1500);
        Assert.False(a.IsCompleted);
        Assert.False(b.IsCompleted);
        await tx.CommitAsync();

        var statuses = new[] { (await a).StatusCode, (await b).StatusCode };
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], statuses.Order());
        await using var db = Db();
        Assert.Equal(1, await db.Set<OrgMember>().CountAsync(m => m.OrganizationId == OrgId && m.Role == OrgMemberRole.OrgAdmin && m.LeftAtUtc == null));
    }

    private async Task<(Guid UserId, Guid ScimId)> LinkedAsync(string email, byte role, bool retireSeedAdmin)
    {
        var userId = await SeedUserAsync(email, password: "hash");
        Seed.Set<OrgMember>().Add(new OrgMember { OrganizationId = OrgId, AppUserId = userId, Role = role, JoinedAtUtc = DateTime.UtcNow });
        if (retireSeedAdmin)
            (await Seed.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == AdminId)).LeftAtUtc = DateTime.UtcNow;
        await Seed.SaveChangesAsync();
        return (userId, await CreateAsync(email));
    }

    private async Task AssertUntouchedAsync(Guid userId, Guid scimId)
    {
        await using var db = Db();
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == userId)).LeftAtUtc);
        var user = await db.Set<AppUser>().SingleAsync(u => u.Id == userId);
        Assert.Null(user.DeprovisionedAtUtc);
        var scim = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
        Assert.True(scim.Active);
    }
}
