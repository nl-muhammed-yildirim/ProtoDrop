using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using wa.application.Limits;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-027-01 (AC-027-1, FR-027-1, FR-027-5): GET /api/v1/collections/{id}/entries over a real host.
/// Fresh Azurite + SQL 2022 per fact; the host starts after the feature.collect gate row is set.
/// </summary>
public class CollectionDashboardEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private AzuriteContainer _azurite = null!;
    private MsSqlContainer _sql = null!;
    private WaDbContext _db = null!;
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;
    private Guid _proUserId;
    private Guid _otherProUserId;
    private Guid _freeUserId;

    public async Task InitializeAsync()
    {
        _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.37.0").Build();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}").ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");

        _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        _proUserId = await SeedUserAsync("pro", "dash-pro@x.com");
        _otherProUserId = await SeedUserAsync("pro", "dash-other@x.com");
        _freeUserId = await SeedUserAsync(Plan.DefaultCode, "dash-free@x.com");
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
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Dash User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task StartAsync(bool gateOn)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Collect);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new WebApplicationFactory<Program>();
        _client = _factory.CreateClient();
    }

    private async Task<Guid> SeedCollectionAsync(Guid ownerId, string linkId, byte status = CollectionStatus.Open)
    {
        var c = new Collection
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = ownerId,
            Title = "Client onboarding",
            LinkId = linkId,
            Status = status,
            CreatedAtUtc = DateTime.UtcNow,
            RequireName = true,
            RequireEmail = false,
            RequireFiles = true
        };
        _db.Set<Collection>().Add(c);
        await _db.SaveChangesAsync();
        return c.Id;
    }

    private async Task<Guid> SeedEntryAsync(Guid collectionId, string? name, string? email, int fileCount, long sizeBytes, byte status, DateTime createdAtUtc)
    {
        var e = new CollectionEntry
        {
            Id = Guid.NewGuid(),
            CollectionId = collectionId,
            SenderName = name,
            SenderEmail = email,
            FileCount = fileCount,
            SizeBytes = sizeBytes,
            Status = status,
            CreatedAtUtc = createdAtUtc
        };
        _db.Set<CollectionEntry>().Add(e);
        await _db.SaveChangesAsync();
        return e.Id;
    }

    private static HttpRequestMessage Get(Guid? userId, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (userId is { } id)
        {
            // Forged wa.session cookie — same idiom as CreateCollectionEndpointTests.
            var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
            var unsigned = $"{id:N}|{exp}";
            var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
            request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}");
        }
        return request;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<JsonElement> GetOkAsync(Guid userId, string path)
    {
        using var response = await _client!.SendAsync(Get(userId, path));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonOf(response);
    }

    [Fact]
    public async Task ThreeEntries_ListedNewestFirst_WithPersonSizeStatusTime() // AC-027-1
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var other = await SeedCollectionAsync(_proUserId, "abcd2346");
        var now = DateTime.UtcNow;
        var oldest = await SeedEntryAsync(cid, "Maria", "maria@x.com", 2, 1234, CollectionEntryStatus.Received, now.AddHours(-3));
        var middle = await SeedEntryAsync(cid, null, null, 1, 50, CollectionEntryStatus.Accepted, now.AddHours(-2));
        var newest = await SeedEntryAsync(cid, "Joe", null, 3, 9999, CollectionEntryStatus.Declined, now.AddHours(-1));
        await SeedEntryAsync(other, "Elsewhere", null, 1, 1, CollectionEntryStatus.Received, now);

        var body = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries");

        Assert.Equal(3, body.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
        var col = body.GetProperty("collection");
        Assert.Equal(cid.ToString("n"), col.GetProperty("id").GetString());
        Assert.Equal("Client onboarding", col.GetProperty("title").GetString());
        Assert.Equal("abcd2345", col.GetProperty("linkId").GetString());
        Assert.Equal("open", col.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, col.GetProperty("dueAt").ValueKind);

        var items = body.GetProperty("items");
        Assert.Equal(3, items.GetArrayLength());
        Assert.Equal(newest.ToString("n"), items[0].GetProperty("id").GetString());
        Assert.Equal(middle.ToString("n"), items[1].GetProperty("id").GetString());
        Assert.Equal(oldest.ToString("n"), items[2].GetProperty("id").GetString());

        Assert.Equal("Joe", items[0].GetProperty("senderName").GetString());
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("senderEmail").ValueKind);
        Assert.Equal(3, items[0].GetProperty("fileCount").GetInt32());
        Assert.Equal(9999, items[0].GetProperty("sizeBytes").GetInt64());
        Assert.Equal("declined", items[0].GetProperty("status").GetString());
        Assert.EndsWith("Z", items[0].GetProperty("submittedAt").GetString());

        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("senderName").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("senderEmail").ValueKind);
        Assert.Equal("accepted", items[1].GetProperty("status").GetString());

        Assert.Equal("Maria", items[2].GetProperty("senderName").GetString());
        Assert.Equal("maria@x.com", items[2].GetProperty("senderEmail").GetString());
        Assert.Equal(2, items[2].GetProperty("fileCount").GetInt32());
        Assert.Equal(1234, items[2].GetProperty("sizeBytes").GetInt64());
        Assert.Equal("received", items[2].GetProperty("status").GetString());
    }

    [Fact]
    public async Task ThirtyEntries_PagedByCursor_25Then5_NoOverlap() // FR-027-5
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var baseTime = DateTime.UtcNow.AddHours(-1);
        for (var i = 0; i < 30; i++)
        {
            // Pairs share one timestamp so the Id tie-break is exercised.
            await SeedEntryAsync(cid, $"S{i}", null, 1, 10, CollectionEntryStatus.Received, baseTime.AddMinutes(i / 2));
        }

        var page1 = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries");
        var cursor = page1.GetProperty("nextCursor").GetString();
        Assert.Equal(25, page1.GetProperty("items").GetArrayLength());
        Assert.NotNull(cursor);
        Assert.Equal(30, page1.GetProperty("total").GetInt32());

        var page2 = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?cursor={Uri.EscapeDataString(cursor!)}");
        Assert.Equal(5, page2.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);
        Assert.Equal(30, page2.GetProperty("total").GetInt32());

        var all = page1.GetProperty("items").EnumerateArray().Concat(page2.GetProperty("items").EnumerateArray()).ToList();
        Assert.Equal(30, all.Select(x => x.GetProperty("id").GetString()).Distinct().Count());
        var times = all.Select(x => DateTime.Parse(x.GetProperty("submittedAt").GetString()!, null, System.Globalization.DateTimeStyles.RoundtripKind)).ToList();
        for (var i = 1; i < times.Count; i++) Assert.True(times[i] <= times[i - 1]);
    }

    [Fact]
    public async Task LimitTwo_WalksAllPages()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var baseTime = DateTime.UtcNow.AddHours(-1);
        for (var i = 0; i < 5; i++) await SeedEntryAsync(cid, $"S{i}", null, 1, 10, CollectionEntryStatus.Received, baseTime.AddMinutes(i));

        var sizes = new List<int>();
        string? cursor = null;
        do
        {
            var path = $"/api/v1/collections/{cid:N}/entries?limit=2" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
            var body = await GetOkAsync(_proUserId, path);
            sizes.Add(body.GetProperty("items").GetArrayLength());
            cursor = body.GetProperty("nextCursor").ValueKind == JsonValueKind.Null ? null : body.GetProperty("nextCursor").GetString();
        } while (cursor is not null);

        Assert.Equal(new[] { 2, 2, 1 }, sizes);
    }

    [Fact]
    public async Task NoEntries_EmptyItemsTotalZero()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");

        var body = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries");

        Assert.Equal(0, body.GetProperty("total").GetInt32());
        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task ClosedCollection_StillListsEntries_StatusClosed()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.Closed);
        await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Done, DateTime.UtcNow.AddHours(-1));

        var body = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries");

        Assert.Equal("closed", body.GetProperty("collection").GetProperty("status").GetString());
        Assert.Equal("done", body.GetProperty("items")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task ForeignOwner_UnknownId_MalformedId_AllNotFound()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Received, DateTime.UtcNow.AddHours(-1));

        var requests = new[]
        {
            (_otherProUserId, $"/api/v1/collections/{cid:N}/entries"),
            (_proUserId, $"/api/v1/collections/{Guid.NewGuid():N}/entries"),
            (_proUserId, "/api/v1/collections/xyz/entries")
        };
        foreach (var (user, path) in requests)
        {
            using var response = await _client!.SendAsync(Get(user, path));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("NOT_FOUND", (await JsonOf(response)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task NoCookie_Unauthenticated()
    {
        await StartAsync(gateOn: true);

        using var response = await _client!.SendAsync(Get(null, $"/api/v1/collections/{Guid.NewGuid():N}/entries"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task GateOff_FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        using var response = await _client!.SendAsync(Get(_proUserId, $"/api/v1/collections/{Guid.NewGuid():N}/entries"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("cursor=!!!")]
    [InlineData("limit=0")]
    [InlineData("limit=26")]
    public async Task MalformedCursor_And_BadLimit_Validation(string query)
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");

        using var response = await _client!.SendAsync(Get(_proUserId, $"/api/v1/collections/{cid:N}/entries?{query}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task FreeOwner_StillListsOwnEntries()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_freeUserId, "abcd2345");
        await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Received, DateTime.UtcNow.AddHours(-1));

        var body = await GetOkAsync(_freeUserId, $"/api/v1/collections/{cid:N}/entries");

        Assert.Equal(1, body.GetProperty("total").GetInt32());
    }
}
