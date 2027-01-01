using System.Security.Cryptography;
using System.Text;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using wa.application.UseCases.Organizations;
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

        Assert.Equal(SsoLinkOutcome.Linked, (await Store.LinkAsync(localId, OrgId, ExternalId("sub-local"), DateTime.UtcNow, CancellationToken.None)).Outcome);

        await using var db = Db();
        var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
        Assert.Equal(localId, row.AppUserId);
        Assert.Equal(ScimOwnership.Linked, row.Ownership);
        Assert.True(await db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == OrgId && m.AppUserId == localId && m.LeftAtUtc == null));
    }

    private async Task<Guid> CreateInactiveAsync(string email)
    {
        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody(email, active: false));
        Assert.Equal(System.Net.HttpStatusCode.Created, r.StatusCode);
        return Guid.Parse(await IdOf(r));
    }

    private async Task AddMemberAsync(Guid userId, byte role = OrgMemberRole.Member, DateTime? leftAtUtc = null)
    {
        Seed.Set<OrgMember>().Add(new OrgMember { OrganizationId = OrgId, AppUserId = userId, Role = role, JoinedAtUtc = DateTime.UtcNow, LeftAtUtc = leftAtUtc });
        await Seed.SaveChangesAsync();
    }

    private async Task AcceptInviteAsync(Guid userId, string email)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        Seed.Set<AuthToken>().Add(new AuthToken
        {
            Id = Guid.NewGuid(),
            Email = email,
            TokenHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))),
            Purpose = AuthToken.OrgInvitePurpose,
            OrganizationId = OrgId,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(3),
            CreatedAtUtc = DateTime.UtcNow
        });
        await Seed.SaveChangesAsync();
        using var scope = Host.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(new AcceptOrgInviteCommand(userId, token));
    }

    private async Task AssertMembershipEndedByScimAsync(Guid userId, Guid scimId)
    {
        await using var db = Db();
        var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
        Assert.Equal(userId, row.AppUserId);
        Assert.Equal(ScimOwnership.Linked, row.Ownership);
        Assert.False(row.Active);
        Assert.NotNull((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == userId)).LeftAtUtc);
        var user = await db.Set<AppUser>().SingleAsync(u => u.Id == userId);
        Assert.Null(user.DeprovisionedAtUtc); // linked accounts keep their sessions
        Assert.Null(user.ExternalId); // the organization's SSO link ends with the membership
        Assert.True(await db.Set<OrgAuditEntry>().AnyAsync(a => a.OrganizationId == OrgId && a.EntityId == scimId
            && a.Action == OrgAuditEntry.ScimUserSyncedAction && a.DetailsJson!.Contains(ScimProtocol.ActionDeactivated)));
    }

    [Fact]
    public async Task Link_InactivePendingResource_IsAttached_AndEndsTheMembership()
    {
        var localId = await SeedUserAsync("local@contoso.com", password: "hash");
        var scimId = await CreateInactiveAsync("local@contoso.com");

        var result = await Store.LinkAsync(localId, OrgId, ExternalId("sub-local"), DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(SsoLinkOutcome.Linked, result.Outcome);
        Assert.Equal(scimId, result.ScimDeactivatedId);
        await AssertMembershipEndedByScimAsync(localId, scimId);

        Assert.Equal(System.Net.HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(true))).StatusCode);
        await using var db = Db();
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == localId)).LeftAtUtc);
    }

    [Fact]
    public async Task Link_LastActiveAdmin_KeepsMembership_RowStaysPending()
    {
        var localId = await SeedUserAsync("local@contoso.com", password: "hash");
        var scimId = await CreateInactiveAsync("local@contoso.com");
        await AddMemberAsync(localId, OrgMemberRole.OrgAdmin);
        await Seed.Set<OrgMember>().Where(m => m.OrganizationId == OrgId && m.AppUserId == AdminId).ExecuteUpdateAsync(s => s.SetProperty(m => m.LeftAtUtc, DateTime.UtcNow));

        var result = await Store.LinkAsync(localId, OrgId, ExternalId("sub-local"), DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(SsoLinkOutcome.Linked, result.Outcome);
        Assert.Null(result.ScimDeactivatedId);
        await using var db = Db();
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == localId)).LeftAtUtc);
        var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
        Assert.Null(row.AppUserId);
        Assert.Equal(ScimOwnership.Pending, row.Ownership);

        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);

        await using var after = Db();
        Assert.Equal(ScimOwnership.Pending, (await after.Set<ScimUser>().SingleAsync(s => s.Id == scimId)).Ownership);
        Assert.Null((await after.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == localId)).LeftAtUtc);
    }

    [Fact]
    public async Task Link_Again_ByOffboardedMember_DoesNotKeepTheExternalId()
    {
        var localId = await SeedUserAsync("local@contoso.com", password: "hash");
        var scimId = await CreateInactiveAsync("local@contoso.com");
        await Store.LinkAsync(localId, OrgId, ExternalId("sub-local"), DateTime.UtcNow, CancellationToken.None);

        var result = await Store.LinkAsync(localId, OrgId, ExternalId("sub-local"), DateTime.UtcNow, CancellationToken.None);

        Assert.Null(result.ScimDeactivatedId);
        await AssertMembershipEndedByScimAsync(localId, scimId);
    }

    [Fact]
    public async Task Post_InactiveForAnActiveMember_EndsTheMembership()
    {
        var aliceId = await SeedUserAsync("alice@contoso.com");
        await AddMemberAsync(aliceId);

        var scimId = await CreateInactiveAsync("alice@contoso.com");

        await using var db = Db();
        var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
        Assert.Equal(ScimOwnership.Linked, row.Ownership);
        Assert.False(row.Active);
        Assert.NotNull((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == aliceId)).LeftAtUtc);
    }

    [Fact]
    public async Task Post_InactiveForTheLastActiveAdmin_Is409_NothingWritten()
    {
        var aliceId = await SeedUserAsync("alice@contoso.com");
        await AddMemberAsync(aliceId, OrgMemberRole.OrgAdmin);
        await Seed.Set<OrgMember>().Where(m => m.OrganizationId == OrgId && m.AppUserId == AdminId).ExecuteUpdateAsync(s => s.SetProperty(m => m.LeftAtUtc, DateTime.UtcNow));

        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody("alice@contoso.com", active: false));

        Assert.Equal(System.Net.HttpStatusCode.Conflict, r.StatusCode);
        await using var db = Db();
        Assert.False(await db.Set<ScimUser>().AnyAsync(s => s.OrganizationId == OrgId));
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == aliceId)).LeftAtUtc);
    }

    [Fact]
    public async Task Patch_InactiveLinkedResource_WithAnActiveMembership_EndsIt()
    {
        var aliceId = await SeedUserAsync("alice@contoso.com");
        await AddMemberAsync(aliceId);
        var scimId = await CreateInactiveAsync("alice@contoso.com");
        await Seed.Set<OrgMember>().Where(m => m.OrganizationId == OrgId && m.AppUserId == aliceId).ExecuteUpdateAsync(s => s.SetProperty(m => m.LeftAtUtc, (DateTime?)null));

        Assert.Equal(System.Net.HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);

        await AssertMembershipEndedByScimAsync(aliceId, scimId);
    }

    [Fact]
    public async Task CreateJit_WithInactivePendingResourceRenamedToTheAddress_EndsTheMembership()
    {
        await SeedUserAsync("bob@contoso.com");
        var scimId = await CreateAsync("bob@contoso.com"); // not a member: pending
        Assert.Equal(System.Net.HttpStatusCode.OK, (await ScimAsync(HttpMethod.Put, $"/Users/{scimId}", UserBody("carol@contoso.com", active: false))).StatusCode);
        var planId = await Seed.Set<Plan>().Where(p => p.Code == Plan.DefaultCode).Select(p => p.Id).FirstAsync();
        var carol = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = "carol@contoso.com",
            EmailConfirmed = true,
            DisplayName = "Carol",
            PlanId = planId,
            Theme = "system",
            CreatedAtUtc = DateTime.UtcNow,
            PrimaryOrgId = OrgId,
            ExternalId = ExternalId("sub-carol"),
            ProvisioningSource = ProvisioningSource.SsoJit,
        };

        var result = await Store.CreateJitAsync(carol, OrgId, DateTime.UtcNow, CancellationToken.None);

        Assert.True(result.Created);
        Assert.Equal(scimId, result.ScimDeactivatedId);
        await AssertMembershipEndedByScimAsync(carol.Id, scimId);
    }

    [Fact]
    public async Task Patch_PendingResourceRenamedConcurrently_IsNotAttachedToTheOldAddress()
    {
        var bobId = await SeedUserAsync("bob@contoso.com");
        var scimId = await CreateAsync("bob@contoso.com"); // not a member yet: pending
        await AddMemberAsync(bobId);
        await using var holder = Db();
        await using var tx = await holder.Database.BeginTransactionAsync();
        // The request reads the row as bob, then waits for bob's account lock while the row is renamed.
        await holder.Database.ExecuteSqlRawAsync("SELECT 1 FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Email] = {0} AND [DeletedAtUtc] IS NULL", "bob@contoso.com");

        var request = ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));
        await Task.Delay(1500);
        Assert.False(request.IsCompleted);
        await Seed.Set<ScimUser>().Where(s => s.Id == scimId).ExecuteUpdateAsync(s => s.SetProperty(u => u.UserName, "carol@contoso.com"));
        await tx.CommitAsync();

        Assert.Equal(System.Net.HttpStatusCode.OK, (await request).StatusCode);
        await using var db = Db();
        var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
        Assert.Null(row.AppUserId);
        Assert.Equal(ScimOwnership.Pending, row.Ownership);
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == bobId)).LeftAtUtc);
    }

    [Fact]
    public async Task Patch_PendingResourceRenamedConcurrentlyToAMember_IsAttachedOnRetry_AndEndsThatMembership()
    {
        var bobId = await SeedUserAsync("bob@contoso.com");
        var scimId = await CreateAsync("bob@contoso.com"); // not a member: pending
        var carolId = await SeedUserAsync("carol@contoso.com");
        await AddMemberAsync(carolId);
        await using var holder = Db();
        await using var tx = await holder.Database.BeginTransactionAsync();
        // The request reads the row as bob, then waits for bob's account lock while the row is renamed to carol.
        await holder.Database.ExecuteSqlRawAsync("SELECT 1 FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Email] = {0} AND [DeletedAtUtc] IS NULL", "bob@contoso.com");

        var request = ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));
        await Task.Delay(1500);
        Assert.False(request.IsCompleted);
        await Seed.Set<ScimUser>().Where(s => s.Id == scimId).ExecuteUpdateAsync(s => s.SetProperty(u => u.UserName, "carol@contoso.com"));
        await tx.CommitAsync();

        Assert.Equal(System.Net.HttpStatusCode.OK, (await request).StatusCode);
        await AssertMembershipEndedByScimAsync(carolId, scimId);
        await using var db = Db();
        Assert.False(await db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == OrgId && m.AppUserId == bobId));
    }

    [Fact]
    public async Task Accept_InactivePendingResource_EndsTheMembership_AndPublishes()
    {
        var localId = await SeedUserAsync("local@contoso.com", password: "hash");
        var scimId = await CreateInactiveAsync("local@contoso.com");
        Host.Publisher.Published.Clear();

        await AcceptInviteAsync(localId, "local@contoso.com");

        await AssertMembershipEndedByScimAsync(localId, scimId);
        Assert.Single(Host.Publisher.Published, e => e.Type == EventType.ScimUserSynced);
    }

    [Fact]
    public async Task Accept_ReinviteOfLinkedInactiveResource_EndsTheMembershipAgain()
    {
        var localId = await SeedUserAsync("local@contoso.com", password: "hash");
        await AddMemberAsync(localId);
        var scimId = await CreateAsync("local@contoso.com");
        Assert.Equal(System.Net.HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);
        Host.Publisher.Published.Clear();

        await AcceptInviteAsync(localId, "local@contoso.com");

        await AssertMembershipEndedByScimAsync(localId, scimId);
        Assert.Single(Host.Publisher.Published, e => e.Type == EventType.ScimUserSynced);
    }

    [Fact]
    public async Task Put_RenamesPendingResourceToAMember_AndDeactivates_EndsThatMembership()
    {
        await SeedUserAsync("bob@contoso.com");
        var scimId = await CreateAsync("bob@contoso.com"); // not a member: pending
        var aliceId = await SeedUserAsync("alice@contoso.com");
        await AddMemberAsync(aliceId);

        var r = await ScimAsync(HttpMethod.Put, $"/Users/{scimId}", UserBody("alice@contoso.com", active: false));

        Assert.Equal(System.Net.HttpStatusCode.OK, r.StatusCode);
        await AssertMembershipEndedByScimAsync(aliceId, scimId);
    }

    [Fact]
    public async Task DepartedMember_IsNotAttached()
    {
        var localId = await SeedUserAsync("local@contoso.com");
        await AddMemberAsync(localId, leftAtUtc: DateTime.UtcNow);
        var scimId = await CreateAsync("local@contoso.com");

        Assert.Equal(System.Net.HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);

        await using var db = Db();
        var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == scimId);
        Assert.Null(row.AppUserId);
        Assert.Equal(ScimOwnership.Pending, row.Ownership);
    }

    [Fact]
    public async Task AccountAlreadyUsedByAnotherResource_IsNotAttached()
    {
        var aliceId = await SeedUserAsync("alice@contoso.com");
        await AddMemberAsync(aliceId);
        var first = await CreateAsync("alice@contoso.com"); // linked
        var renamed = await ScimAsync(HttpMethod.Put, $"/Users/{first}", UserBody("alice2@contoso.com"));
        Assert.Equal(System.Net.HttpStatusCode.OK, renamed.StatusCode);
        await SeedUserAsync("bob@contoso.com");
        var second = await CreateAsync("bob@contoso.com"); // pending

        var r = await ScimAsync(HttpMethod.Put, $"/Users/{second}", UserBody("alice@contoso.com", active: false));

        Assert.Equal(System.Net.HttpStatusCode.OK, r.StatusCode);
        await using var db = Db();
        var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == second);
        Assert.Null(row.AppUserId);
        Assert.Equal(ScimOwnership.Pending, row.Ownership);
        Assert.Null((await db.Set<OrgMember>().SingleAsync(m => m.OrganizationId == OrgId && m.AppUserId == aliceId)).LeftAtUtc);
    }
}
