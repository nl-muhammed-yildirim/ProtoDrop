using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Storage;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-036-01 host fixture: the contribution routes over a real host, SQL 2022 and Azurite, with one Pro owner and one open album.
/// Fresh containers per fact (cold FlagsCache); the host starts after the feature.albums gate row is set.
/// </summary>
public abstract class AlbumContributionHost : IAsyncLifetime
{
    protected const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private TestFactory? _factory;

    protected WaDbContext Db { get; private set; } = null!;
    protected BlobServiceClient Blobs { get; private set; } = null!;
    protected HttpClient Client { get; private set; } = null!;
    protected Guid OwnerId { get; private set; }
    protected Guid OtherUserId { get; private set; }
    protected Album Album { get; private set; } = null!;
    protected RecordingPublisher Publisher => _factory!.Publisher;

    public async Task InitializeAsync()
    {
        _azurite = new SharedAzurite();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        var accountUrl = new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}");
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", accountUrl.ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");

        Blobs = new BlobServiceClient(accountUrl, new StorageSharedKeyCredential(AzuriteBuilder.AccountName, AzuriteBuilder.AccountKey));
        await Blobs.GetBlobContainerClient(BlobPaths.StagingContainer).CreateIfNotExistsAsync();
        await Blobs.GetBlobContainerClient(BlobPaths.AlbumsContainer).CreateIfNotExistsAsync();

        _sql = new SharedMsSql();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        Db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await Db.Database.MigrateAsync();

        OwnerId = await SeedUserAsync("album-owner@x.com");
        OtherUserId = await SeedUserAsync("album-other@x.com");
        Album = await SeedAlbumAsync("abcd2345");
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        await Db.DisposeAsync();
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
    }

    private async Task<Guid> SeedUserAsync(string email)
    {
        var planId = await Db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        Db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Album User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await Db.SaveChangesAsync();
        return id;
    }

    protected async Task<Album> SeedAlbumAsync(string linkId)
    {
        var album = new Album { Id = Guid.NewGuid(), OwnerAppUserId = OwnerId, Title = "Summer", LinkId = linkId, CreatedAtUtc = DateTime.UtcNow };
        Db.Set<Album>().Add(album);
        await Db.SaveChangesAsync();
        return album;
    }

    protected Task SetAlbumAsync(byte status, long? maxSizeBytes = null) =>
        Db.Set<Album>().Where(a => a.Id == Album.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status).SetProperty(a => a.MaxSizeBytes, maxSizeBytes));

    /// <summary>Starts the host AFTER the gate row is set (the FlagsCache is cold per fact).</summary>
    protected async Task StartAsync(bool gateOn = true)
    {
        var flag = await Db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Albums);
        flag.Value = gateOn ? "true" : "false";
        await Db.SaveChangesAsync();
        _factory = new TestFactory();
        Client = _factory.CreateClient();
    }

    protected static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    protected Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, Guid? userId = null, string? body = null, string? idempotencyKey = null, string? ip = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (ip is not null) request.Headers.Add("X-Real-IP", ip); // the rate limiter's default RealIpHeader
        if (userId is { } id)
        {
            // Forged wa.session cookie — same idiom as AlbumEndpointTests.Req.
            var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
            var unsigned = $"{id:N}|{exp}";
            var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
            request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}");
        }

        return Client.SendAsync(request);
    }

    /// <summary>Invites through the API and rebuilds the emailed link token from the published link row id.</summary>
    protected async Task<string> InviteAsync(Guid? albumId = null)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/v1/albums/{albumId ?? Album.Id:n}/contributors", OwnerId, "{\"email\":\"maria@example.com\"}");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = Guid.Parse((await JsonOf(response)).GetProperty("id").GetString()!);
        return wa.application.UseCases.Albums.ContributorLinkToken.Create(id, Encoding.UTF8.GetBytes(TestSecret));
    }

    protected Task<HttpResponseMessage> DraftAsync(string? token, Guid? userId, params (string Name, long Size)[] files) =>
        DraftInAsync(Album.Id, token, userId, files);

    protected Task<HttpResponseMessage> DraftInAsync(Guid albumId, string? token, Guid? userId, params (string Name, long Size)[] files) =>
        SendAsync(HttpMethod.Post, $"/api/v1/albums/{albumId:n}/contributions/draft", userId,
            JsonSerializer.Serialize(new { contributorToken = token, files = files.Select(f => new { name = f.Name, sizeBytes = f.Size, contentType = "text/plain" }) }));

    protected Task<HttpResponseMessage> FinalizeAsync(Draft draft, string? token, Guid? userId, string? name = null, string? key = null) =>
        SendAsync(HttpMethod.Post, $"/api/v1/albums/{draft.AlbumId ?? Album.Id:n}/contributions/draft/{draft.Id}/finalize", userId,
            JsonSerializer.Serialize(new
            {
                contributorToken = token,
                contributorName = name,
                files = draft.Files.Select(f => new { fileId = f.FileId, name = f.Name, sizeBytes = f.Size, contentType = "image/png", retries = 0 })
            }),
            key);

    protected sealed record Draft(string Id, List<(string FileId, string Name, long Size)> Files, Guid? AlbumId = null);

    /// <summary>Drafts and stages the files; the draft must succeed.</summary>
    protected Task<Draft> StagedAsync(string? token, Guid? userId, params (string Name, byte[] Bytes)[] files) =>
        StagedInAsync(Album.Id, token, userId, files);

    /// <summary>Drafts and stages the files in the given album; the draft must succeed.</summary>
    protected async Task<Draft> StagedInAsync(Guid albumId, string? token, Guid? userId, params (string Name, byte[] Bytes)[] files)
    {
        using var response = await DraftInAsync(albumId, token, userId, files.Select(f => (f.Name, (long)f.Bytes.Length)).ToArray());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonOf(response);
        var draftId = body.GetProperty("draftId").GetString()!;
        var staged = new List<(string, string, long)>();
        for (var i = 0; i < files.Length; i++)
        {
            var fileId = body.GetProperty("files")[i].GetProperty("fileId").GetString()!;
            var path = BlobPaths.StagingFile(Guid.Parse(draftId), Guid.Parse(fileId));
            var cut = path.IndexOf('/');
            using var ms = new MemoryStream(files[i].Bytes);
            await Blobs.GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(ms, true, default);
            staged.Add((fileId, files[i].Name, files[i].Bytes.Length));
        }

        return new Draft(draftId, staged, albumId);
    }

    protected async Task<HttpResponseMessage> UploadAsync(string? token, Guid? userId, string? name = null, params (string Name, byte[] Bytes)[] files) =>
        await FinalizeAsync(await StagedAsync(token, userId, files), token, userId, name);

    /// <summary>Adds one item of the given size to the album (a blob the owner meter counts).</summary>
    protected async Task SeedItemAsync(Guid albumId, long sizeBytes)
    {
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = $"albums/seed-{Guid.NewGuid():n}", SizeBytes = sizeBytes, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
        Db.Set<BlobRef>().Add(blob);
        Db.Set<AlbumItem>().Add(new AlbumItem { Id = Guid.NewGuid(), AlbumId = albumId, BlobRefId = blob.Id, OriginalName = "seed", SizeBytes = sizeBytes, CreatedAtUtc = DateTime.UtcNow });
        await Db.SaveChangesAsync();
    }

    /// <summary>The pro plan's STORAGE_QUOTA in bytes.</summary>
    protected async Task<long> ProQuotaAsync()
    {
        var limitsJson = await Db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.LimitsJson).FirstAsync();
        return JsonDocument.Parse(limitsJson).RootElement.GetProperty("storageQuota").GetInt64();
    }

    protected Task<List<AlbumItem>> ItemsAsync() => Db.Set<AlbumItem>().AsNoTracking().OrderBy(i => i.SortOrder).ToListAsync();

    protected async Task<int> AlbumBlobCountAsync()
    {
        var count = 0;
        await foreach (var _ in Blobs.GetBlobContainerClient(BlobPaths.AlbumsContainer).GetBlobsAsync()) count++;
        return count;
    }

    private sealed class TestFactory : WebApplicationFactory<Program>
    {
        public RecordingPublisher Publisher { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(Publisher);
            });
        }
    }

    protected sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            lock (Published) Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}

/// <summary>US-036-01: upload by contributor and owner, caps, quota, authorization, replay, rate limit and the feature gate.</summary>
public class AlbumContributionEndpointTests : AlbumContributionHost
{
    [Fact]
    public async Task AC036_1_ContributorUpload_ItemCountedAtOnce()
    {
        await StartAsync();
        var token = await InviteAsync();

        using var response = await UploadAsync(token, null, "Maria", ("a.png", new byte[] { 1, 2, 3 }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var itemId = (await JsonOf(response)).GetProperty("items")[0].GetProperty("id").GetString()!;
        var item = Assert.Single(await ItemsAsync());
        Assert.Equal((itemId, "a.png", 3L, "Maria"), (item.Id.ToString("n"), item.OriginalName, item.SizeBytes, item.ContributorName));
        Assert.Contains(Publisher.Published, e => e.Type == EventType.AlbumItemAdded);

        using var detail = await SendAsync(HttpMethod.Get, $"/api/v1/albums/{Album.Id:n}", OwnerId);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var body = await JsonOf(detail);
        Assert.Equal((1, 3L), (body.GetProperty("itemCount").GetInt32(), body.GetProperty("sizeBytes").GetInt64()));

        using var usage = await SendAsync(HttpMethod.Get, "/api/v1/billing/plan", OwnerId);
        Assert.Equal(3, (await JsonOf(usage)).GetProperty("storage").GetProperty("usedBytes").GetInt64());
    }

    [Fact]
    public async Task AC036_2_OwnerUpload_NoToken_NameNull()
    {
        await StartAsync();

        using var response = await UploadAsync(null, OwnerId, "ignored", ("a.png", new byte[] { 1 }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(Assert.Single(await ItemsAsync()).ContributorName);
    }

    [Fact]
    public async Task AC036_4_ClosedAlbum_Contributor403_Owner201()
    {
        await StartAsync();
        var token = await InviteAsync();
        await SetAlbumAsync(AlbumStatus.Closed);

        using var refused = await DraftAsync(token, null, ("a.png", 1));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("This album is closed.", await refused.Content.ReadAsStringAsync());

        using var owner = await UploadAsync(null, OwnerId, null, ("a.png", new byte[] { 1 }));
        Assert.Equal(HttpStatusCode.Created, owner.StatusCode);
    }

    [Fact]
    public async Task EC036_1_NonImage_Accepted_EC036_2_SameName_BothKept()
    {
        await StartAsync();
        var token = await InviteAsync();

        using var response = await UploadAsync(token, null, null, ("notes.txt", new byte[] { 1 }), ("notes.txt", new byte[] { 2, 3 }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var items = await ItemsAsync();
        Assert.Equal(["notes.txt", "notes.txt"], items.Select(i => i.OriginalName));
        Assert.Equal([0, 1], items.Select(i => i.SortOrder));
    }

    [Fact]
    public async Task EC036_3_OverCap_422_NamesCap_NoBlobsLeft()
    {
        await StartAsync();
        var token = await InviteAsync();
        await SetAlbumAsync(AlbumStatus.Active, 10 * 1024 * 1024);

        using var response = await DraftAsync(token, null, ("big.bin", (10 * 1024 * 1024) + 1));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("TRANSFER_SIZE_EXCEEDED", body);
        Assert.Contains("10 MB", body);
        Assert.Equal(0, await AlbumBlobCountAsync());
    }

    [Fact]
    public async Task ParallelFinalizes_CannotExceedCap()
    {
        await StartAsync();
        var token = await InviteAsync();
        await SetAlbumAsync(AlbumStatus.Active, 10);
        var first = await StagedAsync(token, null, ("a.bin", new byte[6]));
        var second = await StagedAsync(token, null, ("b.bin", new byte[6]));

        var responses = await Task.WhenAll(FinalizeAsync(first, token, null), FinalizeAsync(second, token, null));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity], responses.Select(r => r.StatusCode).Order());
        Assert.Single(await ItemsAsync());
        Assert.Equal(1, await AlbumBlobCountAsync());
    }

    [Fact]
    public async Task AC034_4_CappedAlbumNearlyFull_DraftRefused_NamesCap_NoBlobs()
    {
        await StartAsync();
        var token = await InviteAsync();
        await SetAlbumAsync(AlbumStatus.Active, 2L << 30);
        await SeedItemAsync(Album.Id, (2L << 30) / 20 * 19);

        using var response = await DraftAsync(token, null, ("big.bin", 200L * 1024 * 1024));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("TRANSFER_SIZE_EXCEEDED", body);
        Assert.Contains("2 GB", body);
        Assert.Equal(0, await AlbumBlobCountAsync());
        Assert.Single(await ItemsAsync());
    }

    [Fact]
    public async Task QuotaFilledAfterDraft_Finalize507_NotCap()
    {
        await StartAsync();
        await SetAlbumAsync(AlbumStatus.Active, 10);
        var draft = await StagedAsync(null, OwnerId, ("a.bin", new byte[6]));
        await SeedItemAsync(Album.Id, 6); // the cap is passed too
        var other = await SeedAlbumAsync("qrst2345");
        await SeedItemAsync(other.Id, await ProQuotaAsync());

        using var response = await FinalizeAsync(draft, null, OwnerId);

        Assert.Equal((HttpStatusCode)507, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("STORAGE_QUOTA_EXCEEDED", body);
        Assert.DoesNotContain("can hold at most", body);
        Assert.Equal(0, await AlbumBlobCountAsync());
        Assert.Equal(2, (await ItemsAsync()).Count);
    }

    [Fact]
    public async Task ParallelFinalizes_TwoAlbumsOneOwner_CannotExceedQuota()
    {
        await StartAsync();
        var b = await SeedAlbumAsync("uvwx2345");
        var c = await SeedAlbumAsync("qrst2345");
        await SeedItemAsync(c.Id, await ProQuotaAsync() - 6);
        var first = await StagedAsync(null, OwnerId, ("a.bin", new byte[6]));
        var second = await StagedInAsync(b.Id, null, OwnerId, ("b.bin", new byte[6]));

        var responses = await Task.WhenAll(FinalizeAsync(first, null, OwnerId), FinalizeAsync(second, null, OwnerId));

        Assert.Equal([HttpStatusCode.Created, (HttpStatusCode)507], responses.Select(r => r.StatusCode).Order());
        Assert.Equal(2, (await ItemsAsync()).Count);
        Assert.Equal(1, await AlbumBlobCountAsync());
    }

    [Fact]
    public async Task PlanQuotaUsedUp_507_ContributorSeesNoNumbers()
    {
        await StartAsync();
        var token = await InviteAsync();
        var quota = await ProQuotaAsync();
        var other = await SeedAlbumAsync("wxyz2345");
        await SeedItemAsync(other.Id, quota);

        using var response = await DraftAsync(token, null, ("a.bin", 1));

        Assert.Equal((HttpStatusCode)507, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("This album cannot take more files right now.", body);
        Assert.DoesNotContain(quota.ToString(System.Globalization.CultureInfo.InvariantCulture), body);
    }

    [Fact]
    public async Task OtherUsersSession_404_NoTokenNoSession_401()
    {
        await StartAsync();

        using var other = await DraftAsync(null, OtherUserId, ("a.bin", 1));
        using var detail = await SendAsync(HttpMethod.Get, $"/api/v1/albums/{Album.Id:n}", OtherUserId);
        using var invite = await SendAsync(HttpMethod.Post, $"/api/v1/albums/{Album.Id:n}/contributors", OtherUserId, "{\"email\":\"a@example.com\"}");
        using var anonymous = await DraftAsync(null, null, ("a.bin", 1));

        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, invite.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task SameIdempotencyKey_Replays_OneItem()
    {
        await StartAsync();
        var token = await InviteAsync();
        var draft = await StagedAsync(token, null, ("a.bin", new byte[] { 1 }));

        using var first = await FinalizeAsync(draft, token, null, key: $"contribution-{draft.Id}");
        using var second = await FinalizeAsync(draft, token, null, key: $"contribution-{draft.Id}");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Single(await ItemsAsync());
    }

    [Fact]
    public async Task EleventhDraftInAMinute_429()
    {
        await StartAsync();
        var token = await InviteAsync();
        var path = $"/api/v1/albums/{Album.Id:n}/contributions/draft";
        var json = JsonSerializer.Serialize(new { contributorToken = token, files = new[] { new { name = "a", sizeBytes = 1, contentType = "text/plain" } } });

        for (var i = 0; i < 10; i++)
        {
            using var ok = await SendAsync(HttpMethod.Post, path, body: json, ip: "203.0.113.20");
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        }

        using var limited = await SendAsync(HttpMethod.Post, path, body: json, ip: "203.0.113.20");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("RATE_LIMITED", (await JsonOf(limited)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task GateOff_AllRoutes_FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        HttpResponseMessage[] responses =
        [
            await SendAsync(HttpMethod.Post, $"/api/v1/albums/{Album.Id:n}/contributors", OwnerId, "{\"email\":\"a@example.com\"}"),
            await SendAsync(HttpMethod.Get, $"/api/v1/albums/{Album.Id:n}", OwnerId),
            await SendAsync(HttpMethod.Get, $"/api/v1/public/albums/{Album.LinkId}/contribute?t=x"),
            await DraftAsync(null, OwnerId, ("a", 1)),
            await FinalizeAsync(new Draft(Guid.NewGuid().ToString("n"), []), null, OwnerId)
        ];

        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
        }
    }
}
