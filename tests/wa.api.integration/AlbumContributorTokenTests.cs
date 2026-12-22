using System.Net;
using Microsoft.EntityFrameworkCore;
using wa.domain;

namespace wa.api.integration;

/// <summary>US-036-01 (AC-036-5, EC-036-4, FR-036-5): the life of a contributor link over a real host.</summary>
public class AlbumContributorTokenTests : AlbumContributionHost
{
    private const string Updated = "LINK_EXPIRED";

    private Task<HttpResponseMessage> StateAsync(string token, string? linkId = null) =>
        SendAsync(HttpMethod.Get, $"/api/v1/public/albums/{linkId ?? Album.LinkId}/contribute?t={token}");

    private async Task AssertLinkUpdatedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal(Updated, json.GetProperty("code").GetString());
        Assert.Contains("Your contributor link has been updated", json.ToString());
    }

    [Fact]
    public async Task AC036_5_Reinvite_OldLink410_NewLinkWorks_EC036_4()
    {
        await StartAsync();
        var old = await InviteAsync();
        var fresh = await InviteAsync();

        using var state = await StateAsync(old);
        using var draft = await DraftAsync(old, null, ("a", 1));
        using var finalize = await FinalizeAsync(new Draft(Guid.NewGuid().ToString("n"), [(Guid.NewGuid().ToString("n"), "a", 1)]), old, null);
        using var works = await StateAsync(fresh);

        await AssertLinkUpdatedAsync(state);
        await AssertLinkUpdatedAsync(draft);
        await AssertLinkUpdatedAsync(finalize);
        Assert.Equal(HttpStatusCode.OK, works.StatusCode);
        Assert.Equal("Summer", (await JsonOf(works)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task RevokedBetweenDraftAndFinalize_410_NoItem_NoBlob()
    {
        await StartAsync();
        var old = await InviteAsync();
        var draft = await StagedAsync(old, null, ("a", new byte[] { 1 }));
        await InviteAsync();

        using var finalize = await FinalizeAsync(draft, old, null);

        await AssertLinkUpdatedAsync(finalize);
        Assert.Empty(await ItemsAsync());
        Assert.Equal(0, await AlbumBlobCountAsync());
    }

    [Fact]
    public async Task Expired_410()
    {
        await StartAsync();
        var token = await InviteAsync();
        await Db.Set<ContributorToken>().ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));

        using var state = await StateAsync(token);

        await AssertLinkUpdatedAsync(state);
    }

    [Fact]
    public async Task OtherAlbum_Or_Tampered_404()
    {
        await StartAsync();
        var token = await InviteAsync();
        var other = await SeedAlbumAsync("wxyz2345");

        using var wrongAlbum = await StateAsync(token, other.LinkId);
        using var tampered = await StateAsync((token[0] == 'A' ? "B" : "A") + token[1..]);

        Assert.Equal(HttpStatusCode.NotFound, wrongAlbum.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, tampered.StatusCode);
    }

    [Fact]
    public async Task FR036_5_Name_PrefilledNextTime_AndBlankClears()
    {
        await StartAsync();
        var token = await InviteAsync();

        using var named = await UploadAsync(token, null, "Maria", ("a", new byte[] { 1 }));
        using var state = await StateAsync(token);
        Assert.Equal("Maria", (await JsonOf(state)).GetProperty("contributorName").GetString());

        using var blank = await UploadAsync(token, null, "  ", ("b", new byte[] { 1 }));
        using var after = await StateAsync(token);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await JsonOf(after)).GetProperty("contributorName").ValueKind);
    }
}
