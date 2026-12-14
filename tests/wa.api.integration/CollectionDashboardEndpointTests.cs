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

    private async Task<Guid> SeedCollectionAsync(Guid ownerId, string linkId, byte status = CollectionStatus.Open, DateTime? dueAtUtc = null, DateTime? closedAtUtc = null)
    {
        var c = new Collection
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = ownerId,
            Title = "Client onboarding",
            LinkId = linkId,
            Status = status,
            DueAtUtc = dueAtUtc,
            ClosedAtUtc = closedAtUtc,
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
        Assert.Equal(JsonValueKind.Null, col.GetProperty("graceEndsAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, col.GetProperty("closedAt").ValueKind);
        // US-068-02 [Q1]: the sorted keys are exactly these, createdAt is the creation instant in UTC.
        Assert.Equal(new[] { "closedAt", "createdAt", "dueAt", "graceEndsAt", "id", "linkId", "status", "title" },
            col.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        var createdAt = col.GetProperty("createdAt").GetString()!;
        Assert.EndsWith("Z", createdAt);
        Assert.InRange(Math.Abs((DateTime.Parse(createdAt, null, System.Globalization.DateTimeStyles.RoundtripKind) - DateTime.UtcNow).TotalMinutes), 0, 5);
        // US-068-02 [Q2]: one Received entry in this collection (the other collection's one does not count).
        Assert.Equal(1, body.GetProperty("receivedCount").GetInt32());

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

        // FR-028-5: no due date, never late.
        foreach (var item in items.EnumerateArray())
            Assert.Equal(JsonValueKind.False, item.GetProperty("late").ValueKind);
    }

    [Fact]
    public async Task PastDue_LateAndOnTimeEntries_FlaggedByDueDate() // AC-028-2, FR-028-2
    {
        await StartAsync(gateOn: true);
        var due = DateTime.UtcNow.AddDays(-4);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.PastDue, due);
        var onTime = await SeedEntryAsync(cid, "Early", null, 1, 10, CollectionEntryStatus.Received, due.AddHours(-1));
        var late = await SeedEntryAsync(cid, "Late", null, 1, 10, CollectionEntryStatus.Received, due.AddDays(3));

        var body = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries");

        var items = body.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        var lateRow = items.EnumerateArray().Single(i => i.GetProperty("id").GetString() == late.ToString("n"));
        var onTimeRow = items.EnumerateArray().Single(i => i.GetProperty("id").GetString() == onTime.ToString("n"));
        Assert.True(lateRow.GetProperty("late").GetBoolean());
        Assert.False(onTimeRow.GetProperty("late").GetBoolean());
        Assert.Equal("received", lateRow.GetProperty("status").GetString());
        Assert.Equal("received", onTimeRow.GetProperty("status").GetString());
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
        Assert.Equal(0, body.GetProperty("receivedCount").GetInt32()); // US-068-02 [Q2]
        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task ClosedCollection_StillListsEntries_StatusClosed()
    {
        await StartAsync(gateOn: true);
        var closedAt = DateTime.UtcNow.AddDays(-1);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.Closed, closedAtUtc: closedAt);
        await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Done, DateTime.UtcNow.AddHours(-1));

        var body = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries");

        Assert.Equal("closed", body.GetProperty("collection").GetProperty("status").GetString());
        var closedAtWire = body.GetProperty("collection").GetProperty("closedAt").GetString()!;
        Assert.EndsWith("Z", closedAtWire);
        Assert.True(Math.Abs((DateTime.Parse(closedAtWire, null, System.Globalization.DateTimeStyles.RoundtripKind) - closedAt).TotalMilliseconds) <= 1);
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

    private static List<string> Ids(JsonElement body) => body.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetString()!).ToList();

    [Fact]
    public async Task SearchMaria_OnlyMatching_CaseInsensitive_NameBeforeEmailPartial() // AC-027-3
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var now = DateTime.UtcNow;
        var mariaK = await SeedEntryAsync(cid, "Maria K.", "mk@x.com", 1, 10, CollectionEntryStatus.Received, now.AddHours(-3));
        var mariaL = await SeedEntryAsync(cid, "Maria L.", "ml@x.com", 1, 10, CollectionEntryStatus.Received, now.AddHours(-2));
        await SeedEntryAsync(cid, "John D.", "john@x.com", 1, 10, CollectionEntryStatus.Received, now.AddHours(-4));
        var anon = await SeedEntryAsync(cid, null, "Maria.S@x.com", 1, 10, CollectionEntryStatus.Received, now.AddHours(-1));

        var body = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?q=MARIA");

        Assert.Equal(new[] { mariaL.ToString("n"), mariaK.ToString("n"), anon.ToString("n") }, Ids(body));
        Assert.Equal(4, body.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ExactEmailFirst_ThenName_ThenEmailPartial_ThenRecency()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var now = DateTime.UtcNow;
        var exact = await SeedEntryAsync(cid, "Maria", "Maria@X.com", 1, 10, CollectionEntryStatus.Received, now.AddHours(-5));
        var partial = await SeedEntryAsync(cid, "Anna", "anna.maria@x.com", 1, 10, CollectionEntryStatus.Received, now.AddHours(-1));
        await SeedEntryAsync(cid, "Bob", "bob@x.com", 1, 10, CollectionEntryStatus.Received, now);

        var body = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?q=maria@x.com");

        Assert.Equal(new[] { exact.ToString("n"), partial.ToString("n") }, Ids(body));
        // The SQL CASE agrees with the unit-tested reference definition.
        Assert.Equal(3, wa.domain.Collections.EntrySearch.Rank("maria@x.com", "Maria", "Maria@X.com"));
        Assert.Equal(1, wa.domain.Collections.EntrySearch.Rank("maria@x.com", "Anna", "anna.maria@x.com"));
    }

    [Fact]
    public async Task NoMatch_EmptyItems_NotAnError()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Received, DateTime.UtcNow.AddHours(-1));
        await SeedEntryAsync(cid, "John", null, 1, 10, CollectionEntryStatus.Received, DateTime.UtcNow.AddHours(-2));

        var body = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?q=zzz");

        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
        Assert.Equal(2, body.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task EmptyQ_And_StatusAll_IsFullList()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Received, DateTime.UtcNow.AddHours(-1));
        await SeedEntryAsync(cid, "John", null, 1, 10, CollectionEntryStatus.Accepted, DateTime.UtcNow.AddHours(-2));
        var bare = Ids(await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries"));
        Assert.Equal(2, bare.Count);

        foreach (var query in new[] { "q=&status=", "q=%20%20", "status=all" })
            Assert.Equal(bare, Ids(await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?{query}")));
    }

    [Fact]
    public async Task StatusFilter_Alone_And_CombinedWithQ()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var now = DateTime.UtcNow;
        await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Received, now.AddHours(-3));
        var mariaAccepted = await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Accepted, now.AddHours(-2));
        var johnAccepted = await SeedEntryAsync(cid, "John", null, 1, 10, CollectionEntryStatus.Accepted, now.AddHours(-1));

        var accepted = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?status=accepted");
        var combined = await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?q=maria&status=accepted");

        Assert.Equal(new[] { johnAccepted.ToString("n"), mariaAccepted.ToString("n") }, Ids(accepted));
        Assert.Equal(new[] { mariaAccepted.ToString("n") }, Ids(combined));
        Assert.Equal(3, combined.GetProperty("total").GetInt32());
        // US-068-02 [Q2]: the waiting number is not filtered.
        Assert.Equal(1, accepted.GetProperty("receivedCount").GetInt32());
        Assert.Equal(1, combined.GetProperty("receivedCount").GetInt32());
    }

    [Fact]
    public async Task Search_PagedByCursor_NoOverlap_TermBound()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var baseTime = DateTime.UtcNow.AddHours(-1);
        var marias = new HashSet<string>();
        for (var i = 0; i < 23; i++)
            marias.Add((await SeedEntryAsync(cid, $"Maria {i}", null, 1, 10, CollectionEntryStatus.Received, baseTime.AddMinutes(i / 2))).ToString("n"));
        for (var i = 0; i < 5; i++)
            await SeedEntryAsync(cid, $"John {i}", null, 1, 10, CollectionEntryStatus.Received, baseTime.AddMinutes(i));

        var sizes = new List<int>();
        var seen = new List<string>();
        string? cursor = null;
        string? secondCursor = null;
        do
        {
            var path = $"/api/v1/collections/{cid:N}/entries?q=maria&limit=10" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
            var body = await GetOkAsync(_proUserId, path);
            sizes.Add(body.GetProperty("items").GetArrayLength());
            seen.AddRange(Ids(body));
            cursor = body.GetProperty("nextCursor").ValueKind == JsonValueKind.Null ? null : body.GetProperty("nextCursor").GetString();
            if (sizes.Count == 1) secondCursor = cursor;
        } while (cursor is not null);

        Assert.Equal(new[] { 10, 10, 3 }, sizes);
        Assert.Equal(23, seen.Distinct().Count());
        Assert.True(marias.SetEquals(seen));

        using var otherTerm = await _client!.SendAsync(Get(_proUserId, $"/api/v1/collections/{cid:N}/entries?q=john&cursor={Uri.EscapeDataString(secondCursor!)}"));
        Assert.Equal(HttpStatusCode.BadRequest, otherTerm.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(otherTerm)).GetProperty("code").GetString());
        using var noTerm = await _client!.SendAsync(Get(_proUserId, $"/api/v1/collections/{cid:N}/entries?cursor={Uri.EscapeDataString(secondCursor!)}"));
        Assert.Equal(HttpStatusCode.BadRequest, noTerm.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(noTerm)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task LiteralWildcards_MatchLiterally()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var now = DateTime.UtcNow;
        var percent = await SeedEntryAsync(cid, "100% done", null, 1, 10, CollectionEntryStatus.Received, now.AddHours(-1));
        var underscore = await SeedEntryAsync(cid, "a_b", null, 1, 10, CollectionEntryStatus.Received, now.AddHours(-2));
        var bracket = await SeedEntryAsync(cid, "[x]", null, 1, 10, CollectionEntryStatus.Received, now.AddHours(-3));
        await SeedEntryAsync(cid, "plain", null, 1, 10, CollectionEntryStatus.Received, now.AddHours(-4));

        Assert.Equal(new[] { percent.ToString("n") }, Ids(await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?q=%25")));
        Assert.Equal(new[] { underscore.ToString("n") }, Ids(await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?q=_")));
        Assert.Equal(new[] { bracket.ToString("n") }, Ids(await GetOkAsync(_proUserId, $"/api/v1/collections/{cid:N}/entries?q=%5B")));
    }

    [Fact]
    public async Task QTooLong_And_BadStatus_400()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");

        using var tooLong = await _client!.SendAsync(Get(_proUserId, $"/api/v1/collections/{cid:N}/entries?q={new string('a', 101)}"));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal("Q_TOO_LONG", (await JsonOf(tooLong)).GetProperty("code").GetString());

        foreach (var status in new[] { "bogus", "Accepted" })
        {
            using var bad = await _client!.SendAsync(Get(_proUserId, $"/api/v1/collections/{cid:N}/entries?status={status}"));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal("VALIDATION", (await JsonOf(bad)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task ForeignOwner_WithQuery_NotFound()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        await SeedEntryAsync(cid, "Maria", null, 1, 10, CollectionEntryStatus.Received, DateTime.UtcNow.AddHours(-1));

        using var response = await _client!.SendAsync(Get(_otherProUserId, $"/api/v1/collections/{cid:N}/entries?q=maria"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(response)).GetProperty("code").GetString());
    }
}
