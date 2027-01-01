using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using wa.domain;
using wa.domain.Scim;

namespace wa.api.integration;

/// <summary>US-039-01 (D-55, D-51, D12, D13): a SCIM-created account claimed through its own magic link leaves the org's SCIM control. Races are settled with real row locks.</summary>
public class ScimOwnershipClaimTests : ScimIntegrationBase
{
    private const string Email = "ada@contoso.com";

    private async Task<(Guid ScimId, Guid UserId)> ProvisionAsync(string email = Email)
    {
        var scimId = await CreateAsync(email);
        await using var db = Db();
        return (scimId, (await db.Set<AppUser>().SingleAsync(u => u.Email == email)).Id);
    }

    private async Task<string> SeedMagicLinkAsync(string email)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        Seed.Set<AuthToken>().Add(new AuthToken { Id = Guid.NewGuid(), Email = email, TokenHash = hash, Purpose = 1, ExpiresAtUtc = DateTime.UtcNow.AddMinutes(10), CreatedAtUtc = DateTime.UtcNow });
        await Seed.SaveChangesAsync();
        return raw;
    }

    private async Task<HttpResponseMessage> RedeemAsync(string email = Email)
    {
        var raw = await SeedMagicLinkAsync(email);
        return await Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/magic-link/redeem")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { token = raw }), Encoding.UTF8, "application/json")
        });
    }

    private static async Task AssertLinkExpiredAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Gone, r.StatusCode);
        Assert.False(r.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("wa.session=", StringComparison.Ordinal)));
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        Assert.Equal("LINK_EXPIRED", json.RootElement.GetProperty("code").GetString());
    }

    private async Task<(AppUser User, ScimUser Scim)> ReadAsync(Guid userId)
    {
        await using var db = Db();
        return (await db.Set<AppUser>().SingleAsync(u => u.Id == userId), await db.Set<ScimUser>().AsNoTracking().FirstAsync(s => s.AppUserId == userId || s.UserName == Email));
    }

    [Fact]
    public async Task A_Redeem_ClaimsInOneStep_SourceClearedOwnershipLinked()
    {
        var (_, userId) = await ProvisionAsync();

        var r = await RedeemAsync();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var (user, scim) = await ReadAsync(userId);
        Assert.True(user.EmailConfirmed);
        Assert.Null(user.ProvisioningSource);
        Assert.Equal(ScimOwnership.Linked, scim.Ownership);
    }

    [Fact]
    public async Task B_DeactivationLocksFirst_RedeemIsLinkExpired_NothingClaimed()
    {
        var (_, userId) = await ProvisionAsync();
        await using var holder = Db();
        await using var tx = await holder.Database.BeginTransactionAsync();
        // The holder takes only an update lock: plain reads still pass, so the redeem gets past its unlocked pre-check and waits at the lock-time guard in ConfirmEmailAndClearPasswordAsync.
        await holder.Database.ExecuteSqlRawAsync("SELECT 1 FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", userId);

        var redeem = RedeemAsync();
        await Task.Delay(1500);
        Assert.False(redeem.IsCompleted); // the claim waits on the AppUser update lock
        await holder.Database.ExecuteSqlRawAsync("UPDATE [AppUser] SET DeprovisionedAtUtc = SYSUTCDATETIME() WHERE [Id] = {0}", userId);
        await tx.CommitAsync();

        await AssertLinkExpiredAsync(await redeem);
        var (user, scim) = await ReadAsync(userId);
        Assert.False(user.EmailConfirmed);
        Assert.NotNull(user.DeprovisionedAtUtc);
        Assert.Equal(ScimOwnership.Created, scim.Ownership);
    }

    [Fact]
    public async Task B_ClaimFirst_ThenPatch_AppliesLinkedRulesOnly()
    {
        var (scimId, userId) = await ProvisionAsync();
        Assert.Equal(HttpStatusCode.OK, (await RedeemAsync()).StatusCode);
        var epoch = (await ReadAsync(userId)).User.SessionsValidAfterUtc;

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchDisplayName("Renamed"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);

        await using var db = Db();
        var user = await db.Set<AppUser>().SingleAsync(u => u.Id == userId);
        Assert.Null(user.DeprovisionedAtUtc);
        Assert.Equal(epoch, user.SessionsValidAfterUtc); // a linked deactivation keeps the account's sessions (owner decision)
        Assert.Equal("Ada Lovelace", user.DisplayName); // a claimed account keeps its own name
        Assert.NotNull((await db.Set<OrgMember>().SingleAsync(m => m.AppUserId == userId && m.OrganizationId == OrgId)).LeftAtUtc);
    }

    [Fact]
    public async Task B_ClaimLocksFirst_PatchWaitsThenAppliesLinkedRules()
    {
        var (scimId, userId) = await ProvisionAsync();
        await using var holder = Db();
        await using var tx = await holder.Database.BeginTransactionAsync();
        // Update lock only: the PATCH reads its resource, then waits for the AppUser lock; it must take ownership from the row it reads after the wait (D13).
        await holder.Database.ExecuteSqlRawAsync("SELECT 1 FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", userId);

        var patch = ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false));
        await Task.Delay(1500);
        Assert.False(patch.IsCompleted);
        await holder.Database.ExecuteSqlRawAsync("UPDATE [AppUser] SET EmailConfirmed = 1, ProvisioningSource = NULL WHERE [Id] = {0}", userId);
        await holder.Database.ExecuteSqlRawAsync("UPDATE [ScimUser] SET Ownership = {0} WHERE [AppUserId] = {1}", ScimOwnership.Linked, userId);
        await tx.CommitAsync();

        Assert.Equal(HttpStatusCode.OK, (await patch).StatusCode);
        var (user, _) = await ReadAsync(userId);
        Assert.Null(user.DeprovisionedAtUtc);
        Assert.Null(user.SessionsValidAfterUtc); // a linked deactivation keeps the account's sessions (owner decision)
    }

    [Fact]
    public async Task C_DeprovisionedFirst_ThenRedeem_IsLinkExpired()
    {
        var (scimId, userId) = await ProvisionAsync();
        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);

        await AssertLinkExpiredAsync(await RedeemAsync());

        var (user, _) = await ReadAsync(userId);
        Assert.False(user.EmailConfirmed);
        Assert.NotNull(user.DeprovisionedAtUtc);
    }

    [Fact]
    public async Task D_ClaimedThenDeleted_RePost_IsPending_PatchDoesNotDeprovision()
    {
        var (scimId, userId) = await ProvisionAsync();
        Assert.Equal(HttpStatusCode.OK, (await RedeemAsync()).StatusCode);
        var epoch = (await ReadAsync(userId)).User.SessionsValidAfterUtc;
        Assert.Equal(HttpStatusCode.NoContent, (await ScimAsync(HttpMethod.Delete, $"/Users/{scimId}")).StatusCode);

        var newId = await CreateAsync(Email);

        await using (var db = Db())
        {
            var row = await db.Set<ScimUser>().SingleAsync(s => s.Id == newId);
            Assert.Equal(ScimOwnership.Pending, row.Ownership);
            Assert.Null(row.AppUserId);
            Assert.False(await db.Set<OrgMember>().AnyAsync(m => m.AppUserId == userId && m.OrganizationId == OrgId && m.LeftAtUtc == null));
        }

        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{newId}", PatchActive(false))).StatusCode);
        var (user, _) = await ReadAsync(userId);
        Assert.Null(user.DeprovisionedAtUtc);
        Assert.Equal(epoch, user.SessionsValidAfterUtc); // a linked deactivation keeps the account's sessions (owner decision)
    }

    [Fact]
    public async Task E_OrgRequiresSso_RedeemIsRefused_OwnershipStays()
    {
        var (_, userId) = await ProvisionAsync();
        Seed.Set<IdpConfig>().Add(new IdpConfig
        {
            Id = Guid.NewGuid(),
            OrganizationId = OrgId,
            Provider = IdpProvider.EntraOidc,
            TenantId = "contoso.com",
            ClientId = "abcdef01-2345-6789-abcd-ef0123456789",
            Enforced = true,
            CreatedAtUtc = DateTime.UtcNow
        });
        await Seed.SaveChangesAsync();

        var r = await RedeemAsync();

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        var (user, scim) = await ReadAsync(userId);
        Assert.False(user.EmailConfirmed);
        Assert.Equal(ProvisioningSource.Scim, user.ProvisioningSource);
        Assert.Equal(ScimOwnership.Created, scim.Ownership);
    }

    [Fact]
    public async Task D51_AutoLinkedAccount_RedeemConfirmsNothing_StaysUnderScim()
    {
        var (scimId, userId) = await ProvisionAsync();
        await Seed.Set<AppUser>().Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true).SetProperty(u => u.ExternalId, $"{OrgId:n}:sub-ada"));

        Assert.Equal(HttpStatusCode.OK, (await RedeemAsync()).StatusCode);

        var (user, scim) = await ReadAsync(userId);
        Assert.Equal(ProvisioningSource.Scim, user.ProvisioningSource);
        Assert.Equal(ScimOwnership.Created, scim.Ownership);
        Assert.Equal(HttpStatusCode.OK, (await ScimAsync(HttpMethod.Patch, $"/Users/{scimId}", PatchActive(false))).StatusCode);
        Assert.NotNull((await ReadAsync(userId)).User.DeprovisionedAtUtc);
    }
}
