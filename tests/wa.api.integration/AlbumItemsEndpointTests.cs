using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using wa.application.Blob;
using wa.domain;

namespace wa.api.integration;

/// <summary>US-036-02 (TA-4.1.4): the anonymous items page, and the thumbnail step of the finalize path (D-39).</summary>
public sealed class AlbumItemsEndpointTests : AlbumContributionHost
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private string ItemsUrl(string? linkId = null, string query = "") => $"/api/v1/public/albums/{linkId ?? Album.LinkId}/items{query}";

    private async Task SeedItemsAsync(int count, string type = "image/png")
    {
        for (var n = 1; n <= count; n++)
        {
            var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = $"albums/seed-{Guid.NewGuid():n}", SizeBytes = 1, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
            Db.Set<BlobRef>().Add(blob);
            Db.Set<AlbumItem>().Add(new AlbumItem
            {
                Id = Guid.NewGuid(),
                AlbumId = Album.Id,
                BlobRefId = blob.Id,
                OriginalName = $"p{n}.png",
                SizeBytes = 1,
                ContentType = type,
                SortOrder = n,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        await Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Items_EmptyAlbum_200_EmptyList_NullCursor()
    {
        await StartAsync();

        using var response = await SendAsync(HttpMethod.Get, ItemsUrl());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Items_UnknownLink_404()
    {
        await StartAsync();

        using var unknown = await SendAsync(HttpMethod.Get, ItemsUrl("zzzzzzzz"));
        using var malformed = await SendAsync(HttpMethod.Get, ItemsUrl("bad"));

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
    }

    [Fact]
    public async Task Items_PasswordAlbum_NoToken_401()
    {
        await Db.Set<Album>().Where(a => a.Id == Album.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.PasswordHash, "hash"));
        await SeedItemsAsync(1);
        await StartAsync();

        using var response = await SendAsync(HttpMethod.Get, ItemsUrl());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Items_BadLimitOrCursor_400()
    {
        await StartAsync();

        using var limit = await SendAsync(HttpMethod.Get, ItemsUrl(query: "?limit=26"));
        using var cursor = await SendAsync(HttpMethod.Get, ItemsUrl(query: "?cursor=!!"));

        Assert.Equal(HttpStatusCode.BadRequest, limit.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, cursor.StatusCode);
    }

    [Fact]
    public async Task Items_Pages_Of_25_CoverFirst()
    {
        await SeedItemsAsync(27);
        await StartAsync();

        using var first = await SendAsync(HttpMethod.Get, ItemsUrl());
        var page1 = await JsonOf(first);
        var cursor = page1.GetProperty("nextCursor").GetString()!;
        using var second = await SendAsync(HttpMethod.Get, ItemsUrl(query: $"?cursor={Uri.EscapeDataString(cursor)}"));
        var page2 = await JsonOf(second);

        var items1 = page1.GetProperty("items").EnumerateArray().ToList();
        var items2 = page2.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(25, items1.Count);
        Assert.Equal(2, items2.Count);
        Assert.True(items1[0].GetProperty("isCover").GetBoolean());
        Assert.Equal("p1.png", items1[0].GetProperty("name").GetString());
        Assert.Equal(1, items1.Count(i => i.GetProperty("isCover").GetBoolean()));
        Assert.Equal(["p26.png", "p27.png"], items2.Select(i => i.GetProperty("name").GetString()));
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);
        Assert.Contains("/albums/", items1[0].GetProperty("thumbUrl").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Items_NonImage_NoThumbUrl()
    {
        await SeedItemsAsync(1, "application/pdf");
        await StartAsync();

        using var response = await SendAsync(HttpMethod.Get, ItemsUrl());

        Assert.Equal(JsonValueKind.Null, (await JsonOf(response)).GetProperty("items")[0].GetProperty("thumbUrl").ValueKind);
    }

    private string ItemUrlUrl(string linkId, string itemId) => $"/api/v1/public/albums/{linkId}/items/{itemId}/download-url";

    [Fact]
    public async Task ItemUrl_Image_200_AttachmentSasOnTheItemFile()
    {
        await SeedItemsAsync(1);
        await StartAsync();
        var item = await Db.Set<AlbumItem>().AsNoTracking().FirstAsync(i => i.AlbumId == Album.Id);

        using var response = await SendAsync(HttpMethod.Get, ItemUrlUrl(Album.LinkId, item.Id.ToString("n")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(["expiresAt", "url"], body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        var url = new Uri(body.GetProperty("url").GetString()!);
        Assert.EndsWith($"/albums/{Album.Id:n}/files/{item.Id:n}", url.AbsolutePath, StringComparison.Ordinal);
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        Assert.Equal("r", query["sp"]);
        Assert.Equal("attachment;filename*=UTF-8''p1.png", query["rscd"]);
    }

    [Fact]
    public async Task ItemUrl_DownloadTap_WithPlatform_200_SameAttachmentSas()
    {
        await SeedItemsAsync(1);
        await StartAsync();
        var item = await Db.Set<AlbumItem>().AsNoTracking().FirstAsync(i => i.AlbumId == Album.Id);

        using var response = await SendAsync(HttpMethod.Get, ItemUrlUrl(Album.LinkId, item.Id.ToString("n")) + "?platform=ios");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(["expiresAt", "url"], body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(body.GetProperty("url").GetString()!).Query);
        Assert.Equal("r", query["sp"]);
        Assert.Equal("attachment;filename*=UTF-8''p1.png", query["rscd"]);
    }

    [Fact]
    public async Task ItemUrl_UnknownOrMalformedItem_404()
    {
        await SeedItemsAsync(1);
        await StartAsync();
        var item = await Db.Set<AlbumItem>().AsNoTracking().FirstAsync(i => i.AlbumId == Album.Id);

        using var random = await SendAsync(HttpMethod.Get, ItemUrlUrl(Album.LinkId, Guid.NewGuid().ToString("n")));
        using var bad = await SendAsync(HttpMethod.Get, ItemUrlUrl(Album.LinkId, "bad"));
        using var unknownLink = await SendAsync(HttpMethod.Get, ItemUrlUrl("zzzzzzzz", item.Id.ToString("n")));

        Assert.Equal(HttpStatusCode.NotFound, random.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, bad.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownLink.StatusCode);
    }

    [Fact]
    public async Task ItemUrl_PasswordAlbum_NoToken_401()
    {
        await Db.Set<Album>().Where(a => a.Id == Album.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.PasswordHash, "hash"));
        await SeedItemsAsync(1);
        await StartAsync();
        var item = await Db.Set<AlbumItem>().AsNoTracking().FirstAsync(i => i.AlbumId == Album.Id);

        using var response = await SendAsync(HttpMethod.Get, ItemUrlUrl(Album.LinkId, item.Id.ToString("n")));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<(JsonElement Draft, string DraftId, string FileId, string ThumbId)> DraftWithThumbAsync(byte[] original, byte[]? thumb)
    {
        using var response = await DraftAsync(null, OwnerId, ("a.png", original.Length));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonOf(response);
        var draftId = body.GetProperty("draftId").GetString()!;
        var file = body.GetProperty("files")[0];
        var fileId = file.GetProperty("fileId").GetString()!;
        var thumbId = file.GetProperty("thumbFileId").GetString()!;
        Assert.Equal(wa.domain.AlbumItem.ThumbMaxBytes, body.GetProperty("thumbMaxBytes").GetInt32());
        Assert.False(string.IsNullOrEmpty(file.GetProperty("thumbUploadUrl").GetString()));

        await StageAsync(draftId, fileId, original);
        if (thumb is not null) await StageAsync(draftId, thumbId, thumb);
        return (body, draftId, fileId, thumbId);
    }

    private async Task StageAsync(string draftId, string fileId, byte[] bytes)
    {
        var path = BlobPaths.StagingFile(Guid.Parse(draftId), Guid.Parse(fileId));
        var cut = path.IndexOf('/');
        using var ms = new MemoryStream(bytes);
        await Blobs.GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(ms, true, default);
    }

    private Task<HttpResponseMessage> FinalizeWithThumbAsync(string draftId, string fileId, string thumbId, long size) =>
        SendAsync(HttpMethod.Post, $"/api/v1/albums/{Album.Id:n}/contributions/draft/{draftId}/finalize", OwnerId,
            JsonSerializer.Serialize(new { files = new[] { new { fileId, name = "a.png", sizeBytes = size, contentType = "image/png", retries = 0, thumbFileId = thumbId } } }));

    [Fact]
    public async Task Finalize_WithPngThumb_ThumbBlobExists_ItemsReturnThumbUrl_StorageUnchanged()
    {
        await StartAsync();
        var original = new byte[2048];
        var (_, draftId, fileId, thumbId) = await DraftWithThumbAsync(original, Png);

        using var response = await FinalizeWithThumbAsync(draftId, fileId, thumbId, original.Length);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var item = Assert.Single(await ItemsAsync());
        var thumb = Blobs.GetBlobContainerClient(BlobPaths.AlbumsContainer).GetBlobClient($"{Album.Id:n}/thumbs/{item.Id:n}");
        Assert.True(await thumb.ExistsAsync());
        Assert.Equal("image/png", (await thumb.GetPropertiesAsync()).Value.ContentType);
        Assert.Equal(original.Length, item.SizeBytes);
        Assert.Equal(original.Length, await Db.Set<BlobRef>().SumAsync(b => b.SizeBytes)); // the thumbnail adds no BlobRef: cap and quota are unchanged

        using var items = await SendAsync(HttpMethod.Get, ItemsUrl());
        Assert.False(string.IsNullOrEmpty((await JsonOf(items)).GetProperty("items")[0].GetProperty("thumbUrl").GetString()));
    }

    [Fact]
    public async Task Finalize_WithOversizeThumb_ItemSaved_NoThumbBlob()
    {
        await StartAsync();
        var big = new byte[wa.domain.AlbumItem.ThumbMaxBytes + 1];
        Png.CopyTo(big, 0);
        var (_, draftId, fileId, thumbId) = await DraftWithThumbAsync(new byte[16], big);

        using var response = await FinalizeWithThumbAsync(draftId, fileId, thumbId, 16);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var item = Assert.Single(await ItemsAsync());
        var thumb = Blobs.GetBlobContainerClient(BlobPaths.AlbumsContainer).GetBlobClient($"{Album.Id:n}/thumbs/{item.Id:n}");
        Assert.False(await thumb.ExistsAsync());
    }
}
