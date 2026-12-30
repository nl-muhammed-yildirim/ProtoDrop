using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using wa.application.Limits;
using wa.application.Ports;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-035-02 (AC-035-2, FR-034-2) and US-034-01 (AC-034-1, AC-034-3, FR-034-1, EC-034-4): POST/GET /api/v1/albums and the public album read over a real host.
/// Fresh Azurite + SQL 2022 per fact (cold FlagsCache); the host starts after the feature.albums gate row is set.
/// </summary>
public class AlbumEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _proUserId;
    private Guid _freeUserId;

    public async Task InitializeAsync()
    {
        _azurite = new SharedAzurite();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}").ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");

        _sql = new SharedMsSql();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        _proUserId = await SeedUserAsync("pro", "album-pro@x.com");
        _freeUserId = await SeedUserAsync(Plan.DefaultCode, "album-free@x.com");
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
    }

    private async Task<Guid> SeedUserAsync(string planCode, string email)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == planCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Album User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    /// <summary>Starts the host AFTER the gate row is set (the FlagsCache is cold per fact).</summary>
    private async Task StartAsync(bool gateOn)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Albums);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }

    private HttpRequestMessage Req(HttpMethod method, string url, Guid? userId, string? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (userId is { } id)
        {
            // Forged wa.session cookie — same idiom as EmailNotificationsSettingTests.Req.
            var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
            var unsigned = $"{id:N}|{exp}";
            var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
            request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}");
        }
        return request;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private HttpRequestMessage Post(Guid? userId, string body) => Req(HttpMethod.Post, "/api/v1/albums", userId, body);

    private Task<int> RowCountAsync() => _db.Set<Album>().AsNoTracking().CountAsync();

    private async Task<long> StorageQuotaAsync(string planCode)
    {
        var limitsJson = await _db.Set<Plan>().Where(p => p.Code == planCode).Select(p => p.LimitsJson).FirstAsync();
        return JsonDocument.Parse(limitsJson).RootElement.GetProperty("storageQuota").GetInt64();
    }

    [Fact]
    public async Task Pro_Creates_NoExpiry_PasswordHashed_PublicGetAnswers200_EventRecorded() // AC-034-1, FR-034-1
    {
        await StartAsync(gateOn: true);

        using var created = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Holiday 2026\",\"password\":\"s3cret-pass\"}"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await JsonOf(created);
        var linkId = body.GetProperty("linkId").GetString()!;
        Assert.Equal(8, linkId.Length);
        Assert.False(body.TryGetProperty("expiresAt", out _));
        Assert.True(body.GetProperty("hasPassword").GetBoolean());
        Assert.DoesNotContain("s3cret-pass", body.GetRawText());
        Assert.Equal("active", body.GetProperty("status").GetString());

        var row = await _db.Set<Album>().AsNoTracking().SingleAsync();
        Assert.Equal(_proUserId, row.OwnerAppUserId);
        Assert.Equal(AlbumStatus.Active, row.Status);
        Assert.NotNull(row.PasswordHash);
        Assert.NotEqual("s3cret-pass", row.PasswordHash);
        Assert.Null(row.MaxSizeBytes);

        using var get = await _client.GetAsync($"/api/v1/public/albums/{linkId}"); // no cookie
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var pub = await JsonOf(get);
        Assert.True(pub.GetProperty("passwordRequired").GetBoolean()); // US-034-02: gated without an unlock token
        Assert.Equal(JsonValueKind.Null, pub.GetProperty("title").ValueKind);
        Assert.Equal(["passwordRequired", "status", "title"], pub.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.False(pub.TryGetProperty("expiresAt", out _));

        var envelope = Assert.Single(_factory!.Publisher.Published);
        Assert.Equal(EventType.AlbumCreated, envelope.Type);
    }

    [Fact]
    public async Task Free_Forbidden_NoRow() // AC-034-3
    {
        await StartAsync(gateOn: true);

        using var response = await _client!.SendAsync(Post(_freeUserId, "{\"title\":\"Nope\"}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("FORBIDDEN", body.GetProperty("code").GetString());
        Assert.Contains("Albums require Pro.", body.GetRawText());
        Assert.Equal(0, await RowCountAsync());
    }

    [Fact]
    public async Task MaxSize_AboveQuota_Validation_AtQuota_Created() // FR-034-1
    {
        await StartAsync(gateOn: true);
        var quota = await StorageQuotaAsync("pro");

        using var over = await _client!.SendAsync(Post(_proUserId, $"{{\"title\":\"T\",\"maxSizeBytes\":{quota + 1}}}"));
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        var body = await JsonOf(over);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("maxSizeBytes", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(0, await RowCountAsync());

        using var ok = await _client.SendAsync(Post(_proUserId, $"{{\"title\":\"T\",\"maxSizeBytes\":{quota}}}"));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(quota, (await _db.Set<Album>().AsNoTracking().SingleAsync()).MaxSizeBytes);
    }

    [Fact]
    public async Task TitleTooLong_Validation_NoRow() // FR-034-1
    {
        await StartAsync(gateOn: true);

        using var post = await _client!.SendAsync(Post(_proUserId, $"{{\"title\":\"{new string('a', Album.TitleMaxLength + 1)}\"}}"));

        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
        var body = await JsonOf(post);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("title", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(0, await RowCountAsync());
    }

    [Fact]
    public async Task SameTitleTwice_BothCreated_DistinctLinkIds() // EC-034-4
    {
        await StartAsync(gateOn: true);

        using var a = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Client proofs\"}"));
        using var b = await _client.SendAsync(Post(_proUserId, "{\"title\":\"Client proofs\"}"));

        Assert.Equal(HttpStatusCode.Created, a.StatusCode);
        Assert.Equal(HttpStatusCode.Created, b.StatusCode);
        var linkA = (await JsonOf(a)).GetProperty("linkId").GetString();
        var linkB = (await JsonOf(b)).GetProperty("linkId").GetString();
        Assert.NotEqual(linkA, linkB);
        Assert.Equal(2, await RowCountAsync());
    }

    [Fact]
    public async Task NoCookie_Unauthenticated_OnPostAndList()
    {
        await StartAsync(gateOn: true);

        using var post = await _client!.SendAsync(Post(null, "{\"title\":\"Nope\"}"));
        using var list = await _client.SendAsync(Req(HttpMethod.Get, "/api/v1/albums", null));

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(post)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }

    [Fact]
    public async Task GateOff_AllRoutes_FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        using var post = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Nope\"}"));
        using var list = await _client.SendAsync(Req(HttpMethod.Get, "/api/v1/albums", _proUserId));
        using var get = await _client.GetAsync("/api/v1/public/albums/abcd2345");

        foreach (var r in new[] { post, list, get })
        {
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("FEATURE_DISABLED", (await JsonOf(r)).GetProperty("code").GetString());
        }
        Assert.Equal(0, await RowCountAsync());
    }

    [Fact]
    public async Task List_ReturnsOwnAlbumsNewestFirst_ItemCountZero_Pages() // endpoint 40
    {
        await StartAsync(gateOn: true);
        using var a = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Alpha\"}"));
        await Task.Delay(20);
        using var b = await _client.SendAsync(Post(_proUserId, "{\"title\":\"Beta\"}"));

        using var list = await _client.SendAsync(Req(HttpMethod.Get, "/api/v1/albums", _proUserId));

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var body = await JsonOf(list);
        var items = body.GetProperty("items");
        Assert.Equal(["Beta", "Alpha"], items.EnumerateArray().Select(i => i.GetProperty("title").GetString()!).ToArray());
        Assert.Equal(0, items[0].GetProperty("itemCount").GetInt32());
        Assert.Equal(0, items[0].GetProperty("sizeBytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("maxSizeBytes").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("coverThumbUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);

        using var page1 = await _client.SendAsync(Req(HttpMethod.Get, "/api/v1/albums?limit=1", _proUserId));
        var p1 = await JsonOf(page1);
        Assert.Equal("Beta", p1.GetProperty("items")[0].GetProperty("title").GetString());
        var cursor = p1.GetProperty("nextCursor").GetString()!;
        using var page2 = await _client.SendAsync(Req(HttpMethod.Get, $"/api/v1/albums?limit=1&cursor={Uri.EscapeDataString(cursor)}", _proUserId));
        var p2 = await JsonOf(page2);
        Assert.Equal("Alpha", p2.GetProperty("items")[0].GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, p2.GetProperty("nextCursor").ValueKind);
    }

    private async Task<Guid> SeedBlobAsync()
    {
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = $"albums/seed-{Guid.NewGuid():n}", SizeBytes = 1, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
        _db.Set<BlobRef>().Add(blob);
        await _db.SaveChangesAsync();
        return blob.Id;
    }

    private async Task<(Guid ItemId, Guid BlobId)> SeedItemAsync(Guid albumId, int sortOrder, string contentType)
    {
        var blobId = await SeedBlobAsync();
        var item = new AlbumItem
        {
            Id = Guid.NewGuid(),
            AlbumId = albumId,
            BlobRefId = blobId,
            OriginalName = $"p{sortOrder}.bin",
            SizeBytes = 1,
            ContentType = contentType,
            SortOrder = sortOrder,
            CreatedAtUtc = DateTime.UtcNow
        };
        _db.Set<AlbumItem>().Add(item);
        await _db.SaveChangesAsync();
        return (item.Id, blobId);
    }

    private async Task<Guid> CreateAlbumAsync(string title)
    {
        using var r = await _client!.SendAsync(Post(_proUserId, $"{{\"title\":\"{title}\"}}"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return Guid.Parse((await JsonOf(r)).GetProperty("id").GetString()!);
    }

    [Fact]
    public async Task List_CoverThumbUrl_ChosenCover_ElseFirstItem_NullWhenEmpty() // T-034-01-02, EC-034-3
    {
        await StartAsync(gateOn: true);
        var chosenId = await CreateAlbumAsync("Chosen");
        var firstId = await CreateAlbumAsync("First");
        await CreateAlbumAsync("Empty");
        var docId = await CreateAlbumAsync("Doc");

        await SeedItemAsync(chosenId, 0, "image/png");
        var c1 = await SeedItemAsync(chosenId, 1, "image/png");
        await _db.Set<Album>().Where(x => x.Id == chosenId).ExecuteUpdateAsync(s => s.SetProperty(x => x.CoverBlobRefId, c1.BlobId));

        var f0 = await SeedItemAsync(firstId, 0, "image/png");
        await SeedItemAsync(firstId, 1, "image/png");
        var orphan = await SeedBlobAsync();
        await _db.Set<Album>().Where(x => x.Id == firstId).ExecuteUpdateAsync(s => s.SetProperty(x => x.CoverBlobRefId, orphan));

        await SeedItemAsync(docId, 0, "application/pdf");

        using var list = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/albums", _proUserId));

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var byTitle = (await JsonOf(list)).GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("title").GetString()!);
        Assert.Contains($"{chosenId:N}/thumbs/{c1.ItemId:N}", byTitle["Chosen"].GetProperty("coverThumbUrl").GetString());
        Assert.Contains($"{firstId:N}/thumbs/{f0.ItemId:N}", byTitle["First"].GetProperty("coverThumbUrl").GetString());
        Assert.Equal(JsonValueKind.Null, byTitle["Empty"].GetProperty("coverThumbUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, byTitle["Doc"].GetProperty("coverThumbUrl").ValueKind);
    }

    [Fact]
    public async Task List_OtherUsersAlbumsNotShown()
    {
        await StartAsync(gateOn: true);
        using var created = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Mine\"}"));

        using var list = await _client.SendAsync(Req(HttpMethod.Get, "/api/v1/albums", _freeUserId));

        Assert.Empty((await JsonOf(list)).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task List_MalformedCursorOrLimit_Validation()
    {
        await StartAsync(gateOn: true);

        using var badCursor = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/albums?cursor=%23%23%23", _proUserId));
        using var badLimit = await _client.SendAsync(Req(HttpMethod.Get, "/api/v1/albums?limit=26", _proUserId));

        Assert.Equal(HttpStatusCode.BadRequest, badCursor.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(badCursor)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, badLimit.StatusCode);
    }

    [Fact]
    public async Task PublicGet_MalformedOrUnknownLink_NotFound()
    {
        await StartAsync(gateOn: true);

        using var malformed = await _client!.GetAsync("/api/v1/public/albums/NOPE");
        using var unknown = await _client.GetAsync("/api/v1/public/albums/abcd2345");

        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(malformed)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(unknown)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Schema_AlbumTable_HasNoExpiryColumn() // US-035-02, FR-034-2: "persistent" cannot regress silently
    {
        var columns = await _db.Database
            .SqlQueryRaw<string>("SELECT COLUMN_NAME AS [Value] FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Album'")
            .ToListAsync();

        Assert.Contains("LinkId", columns); // guard: the migrated table is really there
        Assert.DoesNotContain(columns, c => c.Contains("Expire", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task PublicGet_AlbumShared31DaysAgo_StillLoads_ClosedStillResolves() // AC-035-2, EC-035-2
    {
        var createdAt = DateTime.UtcNow.AddDays(-31); // past the story's 30 days and the 7-day transfer clock
        _db.Set<Album>().AddRange(
            new Album { Id = Guid.NewGuid(), OwnerAppUserId = _proUserId, Title = "Kept", LinkId = "keep2345", Status = AlbumStatus.Active, CreatedAtUtc = createdAt },
            new Album { Id = Guid.NewGuid(), OwnerAppUserId = _proUserId, Title = "Shut", LinkId = "shtd2345", Status = AlbumStatus.Closed, CreatedAtUtc = createdAt });
        await _db.SaveChangesAsync();
        await StartAsync(gateOn: true);

        using var open = await _client!.GetAsync("/api/v1/public/albums/keep2345"); // no cookie
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);
        var openBody = await JsonOf(open);
        Assert.Equal("Kept", openBody.GetProperty("title").GetString());
        Assert.Equal("active", openBody.GetProperty("status").GetString());
        Assert.False(openBody.GetProperty("passwordRequired").GetBoolean());
        Assert.False(openBody.TryGetProperty("expiresAt", out _));

        using var closed = await _client.GetAsync("/api/v1/public/albums/shtd2345");
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode); // the link works; the state says closed
        Assert.Equal("closed", (await JsonOf(closed)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task PublicGet_MobileFlag_SameBody() // US-037-01: ?m only feeds album_opened, the reply never changes
    {
        _db.Set<Album>().Add(new Album { Id = Guid.NewGuid(), OwnerAppUserId = _proUserId, Title = "Phone", LinkId = "mbkd2345", Status = AlbumStatus.Active, CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        await StartAsync(gateOn: true);

        foreach (var query in new[] { "?m=1", "?m=junk", "" })
        {
            using var res = await _client!.GetAsync($"/api/v1/public/albums/mbkd2345{query}");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await JsonOf(res);
            Assert.Equal("Phone", body.GetProperty("title").GetString());
            Assert.Equal("active", body.GetProperty("status").GetString());
            Assert.False(body.GetProperty("passwordRequired").GetBoolean());
        }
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

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            lock (Published) Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
