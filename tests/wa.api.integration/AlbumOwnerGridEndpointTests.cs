using System.Net;
using Microsoft.EntityFrameworkCore;
using wa.domain;

namespace wa.api.integration;

/// <summary>T-036-02-02 (TA-4.2 #35/#36/#37, option A): the owner's items routes without a password, and Set as cover over a real host.</summary>
public sealed class AlbumOwnerGridEndpointTests : AlbumContributionHost
{
    private string ItemsUrl(Guid? albumId = null, string query = "") => $"/api/v1/albums/{albumId ?? Album.Id:n}/items{query}";

    private string UrlOf(AlbumItem item, Guid? albumId = null, string query = "") => $"/api/v1/albums/{albumId ?? Album.Id:n}/items/{item.Id:n}/download-url{query}";

    private async Task<List<AlbumItem>> SeedItemsAsync(int count, Guid? albumId = null)
    {
        var list = new List<AlbumItem>();
        for (var n = 1; n <= count; n++)
        {
            var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = $"albums/seed-{Guid.NewGuid():n}", SizeBytes = 1, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
            var item = new AlbumItem
            {
                Id = Guid.NewGuid(),
                AlbumId = albumId ?? Album.Id,
                BlobRefId = blob.Id,
                OriginalName = $"p{n}.png",
                SizeBytes = 1,
                ContentType = "image/png",
                SortOrder = n,
                CreatedAtUtc = DateTime.UtcNow
            };
            Db.Set<BlobRef>().Add(blob);
            Db.Set<AlbumItem>().Add(item);
            list.Add(item);
        }

        await Db.SaveChangesAsync();
        return list;
    }

    private Task SetPasswordAsync() =>
        Db.Set<Album>().Where(a => a.Id == Album.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.PasswordHash, "x"));

    private Task<HttpResponseMessage> PatchAsync(string body, Guid? userId, Guid? albumId = null) =>
        SendAsync(HttpMethod.Patch, $"/api/v1/albums/{albumId ?? Album.Id:n}", userId, body);

    private async Task<Guid?> StoredCoverAsync(Guid? albumId = null) =>
        await Db.Set<Album>().AsNoTracking().Where(a => a.Id == (albumId ?? Album.Id)).Select(a => a.CoverBlobRefId).FirstAsync();

    private async Task<byte> StoredStatusAsync() =>
        await Db.Set<Album>().AsNoTracking().Where(a => a.Id == Album.Id).Select(a => a.Status).FirstAsync();

    [Fact]
    public async Task OwnerItems_PasswordAlbum_NoToken_200_CoverFirst() // AC1
    {
        await SetPasswordAsync();
        var items = await SeedItemsAsync(3);
        await StartAsync();

        using var response = await SendAsync(HttpMethod.Get, ItemsUrl(), OwnerId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = (await JsonOf(response)).GetProperty("items");
        Assert.Equal(3, list.GetArrayLength());
        Assert.True(list[0].GetProperty("isCover").GetBoolean());
        Assert.Equal([items[0].Id.ToString("n"), items[1].Id.ToString("n"), items[2].Id.ToString("n")], list.EnumerateArray().Select(i => i.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task OwnerItemUrl_200_AttachmentSas()
    {
        await SetPasswordAsync();
        var items = await SeedItemsAsync(1);
        await StartAsync();

        using var response = await SendAsync(HttpMethod.Get, UrlOf(items[0]), OwnerId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        var url = body.GetProperty("url").GetString()!;
        Assert.Contains($"/files/{items[0].Id:n}", url);
        Assert.Contains("rscd=attachment", url);
        Assert.NotEqual(default, body.GetProperty("expiresAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task OwnerItemUrl_ItemOfOtherAlbum_404()
    {
        var other = await SeedAlbumAsync("efgh2345");
        var foreign = await SeedItemsAsync(1, other.Id);
        await StartAsync();

        using var response = await SendAsync(HttpMethod.Get, UrlOf(foreign[0]), OwnerId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task NoSession_401_OtherUser_404() // AC4
    {
        var items = await SeedItemsAsync(1);
        await StartAsync();

        using var itemsAnon = await SendAsync(HttpMethod.Get, ItemsUrl());
        using var urlAnon = await SendAsync(HttpMethod.Get, UrlOf(items[0]));
        using var itemsOther = await SendAsync(HttpMethod.Get, ItemsUrl(), OtherUserId);
        using var urlOther = await SendAsync(HttpMethod.Get, UrlOf(items[0]), OtherUserId);

        Assert.Equal(HttpStatusCode.Unauthorized, itemsAnon.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, urlAnon.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, itemsOther.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, urlOther.StatusCode);
    }

    [Fact]
    public async Task GateOff_FeatureDisabled()
    {
        var items = await SeedItemsAsync(1);
        await StartAsync(gateOn: false);

        using var list = await SendAsync(HttpMethod.Get, ItemsUrl(), OwnerId);
        using var url = await SendAsync(HttpMethod.Get, UrlOf(items[0]), OwnerId);

        foreach (var response in new[] { list, url })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task SetCover_MovesItemFirst_GuestGridAndMyAlbumsFollow() // AC2
    {
        var items = await SeedItemsAsync(3);
        await StartAsync();

        using var response = await PatchAsync($"{{\"coverItemId\":\"{items[2].Id:n}\"}}", OwnerId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(Album.Id.ToString("n"), body.GetProperty("id").GetString());
        Assert.Equal("active", body.GetProperty("status").GetString());
        Assert.Equal(items[2].BlobRefId, await StoredCoverAsync());

        using var guest = await SendAsync(HttpMethod.Get, $"/api/v1/public/albums/{Album.LinkId}/items");
        Assert.Equal(items[2].Id.ToString("n"), (await JsonOf(guest)).GetProperty("items")[0].GetProperty("id").GetString());

        using var mine = await SendAsync(HttpMethod.Get, "/api/v1/albums", OwnerId);
        Assert.Contains($"/thumbs/{items[2].Id:N}", (await JsonOf(mine)).GetProperty("items")[0].GetProperty("coverThumbUrl").GetString());

        lock (Publisher.Published) Assert.DoesNotContain(Publisher.Published, e => e.Type == EventType.AlbumStatusChanged);
    }

    [Fact]
    public async Task SetCover_ItemOfOtherAlbum_400_NothingChanges() // AC3
    {
        var other = await SeedAlbumAsync("efgh2345");
        var foreign = await SeedItemsAsync(1, other.Id);
        await SeedItemsAsync(1);
        await StartAsync();

        using var response = await PatchAsync($"{{\"status\":\"closed\",\"coverItemId\":\"{foreign[0].Id:n}\"}}", OwnerId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal("VALIDATION", json.GetProperty("code").GetString());
        Assert.Equal("coverItemId", json.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(AlbumStatus.Active, await StoredStatusAsync());
        Assert.Null(await StoredCoverAsync());
    }

    [Fact]
    public async Task SetCover_OtherUser_404_NothingChanges() // AC4
    {
        var items = await SeedItemsAsync(1);
        await StartAsync();

        using var response = await PatchAsync($"{{\"coverItemId\":\"{items[0].Id:n}\"}}", OtherUserId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(await StoredCoverAsync());
    }

    [Fact]
    public async Task StatusOnly_LeavesCover() // AC5
    {
        var items = await SeedItemsAsync(2);
        await Db.Set<Album>().Where(a => a.Id == Album.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.CoverBlobRefId, items[1].BlobRefId));
        await StartAsync();

        using var response = await PatchAsync("{\"status\":\"closed\"}", OwnerId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(items[1].BlobRefId, await StoredCoverAsync());
    }
}
