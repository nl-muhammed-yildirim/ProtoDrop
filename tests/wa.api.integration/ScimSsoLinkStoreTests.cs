using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using wa.application.UseCases.Sso;
using wa.domain;
using wa.domain.Scim;

namespace wa.api.integration;

/// <summary>US-039-01 (D-50 A, D-51): the SSO link store against a real database — the SCIM-provisioned link and the pending-resource attach.</summary>
public class ScimSsoLinkStoreTests : ScimIntegrationBase
{
    private ISsoAccountStore Store => Host.Services.GetRequiredService<ISsoAccountStore>();

    private string ExternalId(string subject) => $"{OrgId:n}:{subject}";

    private async Task<Guid> ProvisionAsync(string email)
    {
        await CreateAsync(email);
        await using var db = Db();
        return (await db.Set<AppUser>().SingleAsync(u => u.Email == email)).Id;
    }

    [Fact]
    public async Task LinkScimProvisioned_CreatedRow_SetsExternalId_ConfirmsEmail_KeepsSource()
    {
        var userId = await ProvisionAsync("ada@contoso.com");

        Assert.True(await Store.LinkScimProvisionedAsync(userId, OrgId, ExternalId("sub-ada"), DateTime.UtcNow, CancellationToken.None));

        await using var db = Db();
        var user = await db.Set<AppUser>().SingleAsync(u => u.Id == userId);
        Assert.Equal(ExternalId("sub-ada"), user.ExternalId);
        Assert.True(user.EmailConfirmed);
        Assert.Equal(ProvisioningSource.Scim, user.ProvisioningSource); // D-51: the account stays under SCIM control
        Assert.Equal(ScimOwnership.Created, (await db.Set<ScimUser>().SingleAsync(s => s.AppUserId == userId)).Ownership);
    }

    [Fact]
    public async Task LinkScimProvisioned_ExternalIdAlreadySet_IsRefused_NothingChanged()
    {
        var userId = await ProvisionAsync("ada@contoso.com");
        await Seed.Set<AppUser>().Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExternalId, ExternalId("sub-old")));

        Assert.False(await Store.LinkScimProvisionedAsync(userId, OrgId, ExternalId("sub-new"), DateTime.UtcNow, CancellationToken.None));

        await using var db = Db();
        var user = await db.Set<AppUser>().SingleAsync(u => u.Id == userId);
        Assert.Equal(ExternalId("sub-old"), user.ExternalId);
        Assert.False(user.EmailConfirmed);
    }

    [Fact]
    public async Task LinkScimProvisioned_ExternalIdTakenByAnotherAccount_IsRefused()
    {
        var userId = await ProvisionAsync("ada@contoso.com");
        var otherId = await SeedUserAsync("other@contoso.com");
        await Seed.Set<AppUser>().Where(u => u.Id == otherId).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExternalId, ExternalId("sub-1")));

        Assert.False(await Store.LinkScimProvisionedAsync(userId, OrgId, ExternalId("sub-1"), DateTime.UtcNow, CancellationToken.None));

        await using var db = Db();
        Assert.Null((await db.Set<AppUser>().SingleAsync(u => u.Id == userId)).ExternalId);
    }

    [Fact]
    public async Task LinkScimProvisioned_DeprovisionedAccount_IsRefused()
    {
        var userId = await ProvisionAsync("ada@contoso.com");
        await Seed.Set<AppUser>().Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeprovisionedAtUtc, DateTime.UtcNow));

        Assert.False(await Store.LinkScimProvisionedAsync(userId, OrgId, ExternalId("sub-ada"), DateTime.UtcNow, CancellationToken.None));
    }

    [Fact]
    public async Task Link_AttachesPendingScimResource_OfTheSameAddress()
    {
        var localId = await SeedUserAsync("local@contoso.com", password: "hash");
        var scimId = await CreateAsync("local@contoso.com");
        await using (var before = Db())
        {
            var pending = await before.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
            Assert.Equal(ScimOwnership.Pending, pending.Ownership);
            Assert.Null(pending.AppUserId);
        }

        Assert.Equal(SsoLinkOutcome.Linked, await Store.LinkAsync(localId, OrgId, ExternalId("sub-local"), DateTime.UtcNow, CancellationToken.None));

        await using var db = Db();
        var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
        Assert.Equal(localId, row.AppUserId);
        Assert.Equal(ScimOwnership.Linked, row.Ownership);
        Assert.True(await db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == OrgId && m.AppUserId == localId && m.LeftAtUtc == null));
    }

    [Fact]
    public async Task Link_InactivePendingResource_IsAttached_ActiveTrueReachesIt()
    {
        var localId = await SeedUserAsync("local@contoso.com", password: "hash");
        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("local@contoso.com", active: false));
        Assert.Equal(System.Net.HttpStatusCode.Created, r.StatusCode);

        Assert.Equal(SsoLinkOutcome.Linked, await Store.LinkAsync(localId, OrgId, ExternalId("sub-local"), DateTime.UtcNow, CancellationToken.None));

        await using var db = Db();
        var row = await db.Set<ScimUser>().SingleAsync();
        Assert.Equal(localId, row.AppUserId);
        Assert.Equal(ScimOwnership.Linked, row.Ownership);
        Assert.False(row.Active);
        Assert.True(await db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == OrgId && m.AppUserId == localId && m.LeftAtUtc == null)); // membership untouched

        Assert.Equal(System.Net.HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{row.Id}", PatchActive(true))).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{row.Id}", PatchActive(false))).StatusCode);
        await using var after = Db();
        Assert.NotNull((await after.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == localId)).LeftAtUtc);
    }
}
