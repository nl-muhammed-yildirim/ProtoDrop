using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Testcontainers.Azurite;
using wa.application.Blob;
using wa.application.Limits;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// T-030-01-02 (F-SGN-001): GET /api/v1/documents — the sender's document list over a real host.
/// Fresh Azurite + SQL 2022 per fact (cold FlagsCache); the host starts after the feature.sign gate row is set.
/// </summary>
public class MyDocumentsEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _userId;
    private Guid _otherUserId;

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

        _userId = await SeedUserAsync("docs-list@x.com");
        _otherUserId = await SeedUserAsync("docs-other@x.com");
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
    }

    private async Task<Guid> SeedUserAsync(string email)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.DefaultCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Doc User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    /// <summary>Starts the host AFTER the gate row is set (the FlagsCache is cold per fact).</summary>
    private async Task StartAsync(bool gateOn)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Sign);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }

    private HttpRequestMessage Req(string url, Guid? userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (userId is { } id)
        {
            // Forged wa.session cookie, same idiom as DocumentEndpointTests.Req.
            var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
            var unsigned = $"{id:N}|{exp}";
            var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
            request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}");
        }
        return request;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    /// <summary>Seeds a document with two signers, the first <paramref name="signed"/> of them signed.</summary>
    private async Task SeedAsync(Guid owner, string title, string link, byte status, DateTime createdAtUtc, int signed)
    {
        var id = Guid.NewGuid();
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = BlobPaths.DocumentSource(id), SizeBytes = 1, RefCount = 1, CreatedAtUtc = createdAtUtc };
        _db.Set<BlobRef>().Add(blob);
        _db.Set<Document>().Add(new Document { Id = id, OwnerAppUserId = owner, Title = title, LinkId = link, SourceBlobRefId = blob.Id, Status = status, CreatedAtUtc = createdAtUtc });
        for (var i = 0; i < 2; i++)
        {
            _db.Set<DocumentRecipient>().Add(new DocumentRecipient
            {
                Id = Guid.NewGuid(),
                DocumentId = id,
                Address = $"s{i}@example.com",
                Order = i + 1,
                Status = i < signed ? DocumentRecipientStatus.Signed : DocumentRecipientStatus.Pending
            });
        }
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task TwoDocuments_NewestFirst_WithStatusAndProgress()
    {
        await StartAsync(gateOn: true);
        var now = DateTime.UtcNow;
        await SeedAsync(_userId, "NDA", "abcd2345", DocumentStatus.Sending, now.AddHours(-2), signed: 1);
        await SeedAsync(_userId, "Lease", "wxyz2345", DocumentStatus.Completed, now.AddHours(-1), signed: 2);

        var r = await _client!.SendAsync(Req("/api/v1/documents", _userId));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await JsonOf(r);
        var items = body.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("Lease", items[0].GetProperty("title").GetString());
        Assert.Equal("completed", items[0].GetProperty("status").GetString());
        Assert.Equal((2, 2), (items[0].GetProperty("signedCount").GetInt32(), items[0].GetProperty("signerCount").GetInt32()));
        Assert.Equal("wxyz2345", items[0].GetProperty("linkId").GetString());
        Assert.Equal("NDA", items[1].GetProperty("title").GetString());
        Assert.Equal("sending", items[1].GetProperty("status").GetString());
        Assert.Equal((1, 2), (items[1].GetProperty("signedCount").GetInt32(), items[1].GetProperty("signerCount").GetInt32()));
        Assert.False(string.IsNullOrEmpty(items[1].GetProperty("createdAt").GetString()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task OtherUsersDocument_NotListed()
    {
        await StartAsync(gateOn: true);
        await SeedAsync(_userId, "Mine", "abcd2345", DocumentStatus.Sending, DateTime.UtcNow.AddHours(-1), signed: 0);
        await SeedAsync(_otherUserId, "Theirs", "wxyz2345", DocumentStatus.Sending, DateTime.UtcNow.AddHours(-2), signed: 0);

        var body = await JsonOf(await _client!.SendAsync(Req("/api/v1/documents", _userId)));

        var titles = body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()).ToList();
        Assert.Equal(["Mine"], titles);
    }

    [Fact]
    public async Task NoSession_401()
    {
        await StartAsync(gateOn: true);

        var r = await _client!.SendAsync(Req("/api/v1/documents", null));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task MoreThanOnePage_NextCursorLoadsTheRest()
    {
        await StartAsync(gateOn: true);
        var now = DateTime.UtcNow;
        await SeedAsync(_userId, "One", "abcd2345", DocumentStatus.Sending, now.AddHours(-1), signed: 0);
        await SeedAsync(_userId, "Two", "abcd2346", DocumentStatus.Sending, now.AddHours(-2), signed: 0);
        await SeedAsync(_userId, "Three", "abcd2347", DocumentStatus.Sending, now.AddHours(-3), signed: 0);

        var first = await JsonOf(await _client!.SendAsync(Req("/api/v1/documents?limit=2", _userId)));
        var cursor = first.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrEmpty(cursor));
        var second = await JsonOf(await _client.SendAsync(Req($"/api/v1/documents?limit=2&cursor={Uri.EscapeDataString(cursor!)}", _userId)));

        var all = first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray())
            .Select(i => i.GetProperty("title").GetString()).ToList();
        Assert.Equal(["One", "Two", "Three"], all);
        Assert.Equal(2, first.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
    }

    [Theory]
    [InlineData("limit=26")]
    [InlineData("limit=0")]
    [InlineData("cursor=%25%25%25")]
    public async Task BadLimitOrCursor_400Validation(string query)
    {
        await StartAsync(gateOn: true);

        var r = await _client!.SendAsync(Req($"/api/v1/documents?{query}", _userId));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task GateOff_404FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        var r = await _client!.SendAsync(Req("/api/v1/documents", _userId));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(r)).GetProperty("code").GetString());
    }

    private sealed class TestFactory : WebApplicationFactory<Program>;
}
