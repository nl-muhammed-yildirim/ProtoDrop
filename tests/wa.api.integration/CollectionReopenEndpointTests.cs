using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Collections;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-028-03 (FR-028-3/4, AC-028-3/4, EC-028-4/5): POST /api/v1/collections/{id}/reopen over a real host.
/// Fresh Azurite + SQL 2022 per fact; the host starts after the feature.collect gate row is set.
/// </summary>
public class CollectionReopenEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private AzuriteContainer _azurite = null!;
    private MsSqlContainer _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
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

        _proUserId = await SeedUserAsync("pro", "reopen-pro@x.com");
        _otherProUserId = await SeedUserAsync("pro", "reopen-other@x.com");
        _freeUserId = await SeedUserAsync(Plan.DefaultCode, "reopen-free@x.com");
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
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Reopen User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task StartAsync(bool gateOn)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Collect);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }

    private async Task<Guid> SeedCollectionAsync(Guid ownerId, string linkId, byte status = CollectionStatus.Closed, DateTime? dueAtUtc = null, DateTime? closedAtUtc = null)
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
            RequireFiles = false
        };
        _db.Set<Collection>().Add(c);
        await _db.SaveChangesAsync();
        return c.Id;
    }

    private static HttpRequestMessage Request(HttpMethod method, Guid? userId, string path, string? json = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (userId is { } id)
        {
            // Forged wa.session cookie — same idiom as CollectionDashboardEndpointTests.
            var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
            var unsigned = $"{id:N}|{exp}";
            var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
            request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}");
        }
        return request;
    }

    private async Task<Collection> ReadAsync(Guid id) => await _db.Set<Collection>().AsNoTracking().SingleAsync(c => c.Id == id);

    private static HttpRequestMessage Reopen(Guid? userId, string idSegment, string? json) => Request(HttpMethod.Post, userId, $"/api/v1/collections/{idSegment}/reopen", json);

    private static string ReopenPath(Guid id) => $"{id:N}";

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => await _client!.SendAsync(request);

    private List<EventEnvelope> Envelopes()
    {
        lock (_factory!.Publisher.Published) return [.. _factory.Publisher.Published];
    }

    private static string PayloadString(EventEnvelope env, string key)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        return doc.RootElement.GetProperty(key).GetString()!;
    }

    private static string[] Keys(JsonElement body) => body.EnumerateObject().Select(p => p.Name).Order().ToArray();

    private Task<HttpResponseMessage> PublicGetAsync(string linkId) => _client!.GetAsync($"/api/v1/public/collections/{linkId}");

    private Task<HttpResponseMessage> DraftAsync(string linkId) =>
        _client!.PostAsync($"/api/v1/public/collections/{linkId}/submissions/draft",
            new StringContent("{\"files\":[{\"name\":\"a.txt\",\"sizeBytes\":1,\"contentType\":\"text/plain\"}]}", Encoding.UTF8, "application/json"));

    [Fact]
    public async Task Closed_NoDate_OpenAgain_ContributorCanSubmit() // AC-028-3 + AC-028-4
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.Closed, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-3));

        using (var before = await PublicGetAsync("abcd2345"))
            Assert.Equal("closed", (await JsonOf(before)).GetProperty("status").GetString());
        using (var draft = await DraftAsync("abcd2345"))
            Assert.Equal(HttpStatusCode.Forbidden, draft.StatusCode);

        using var response = await SendAsync(Reopen(_proUserId, ReopenPath(cid), "{}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(["dueAt", "graceEndsAt", "id", "status"], Keys(body));
        Assert.Equal(cid.ToString("n"), body.GetProperty("id").GetString());
        Assert.Equal("open", body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("dueAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("graceEndsAt").ValueKind);
        var row = await ReadAsync(cid);
        Assert.Equal(CollectionStatus.Open, row.Status);
        Assert.Null(row.ClosedAtUtc);
        Assert.Null(row.DueAtUtc);

        using (var after = await PublicGetAsync("abcd2345"))
        {
            var pub = await JsonOf(after);
            Assert.Equal("open", pub.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, pub.GetProperty("graceEndsAt").ValueKind);
        }
        using (var draft = await DraftAsync("abcd2345"))
            Assert.Equal(HttpStatusCode.Created, draft.StatusCode);

        var env = Assert.Single(Envelopes());
        Assert.Equal(EventType.CollectionStatusChanged, env.Type);
        Assert.Equal(cid.ToString("n"), env.PartitionKey);
        Assert.Equal("closed", PayloadString(env, "from"));
        Assert.Equal("open", PayloadString(env, "to"));
        Assert.Equal("reopened", PayloadString(env, "reason"));
    }

    [Fact]
    public async Task Closed_FutureDate_StoredWithGraceEnd()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.Closed, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-3));
        var due = DateTime.UtcNow.AddDays(3);

        using var response = await SendAsync(Reopen(_proUserId, ReopenPath(cid), JsonSerializer.Serialize(new { dueAt = due.ToString("O") })));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        var dueAt = body.GetProperty("dueAt").GetDateTime();
        Assert.Equal(due, dueAt.ToUniversalTime(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(dueAt.AddDays(CollectionLifecycle.DueGraceDays), body.GetProperty("graceEndsAt").GetDateTime());
        var row = await ReadAsync(cid);
        Assert.Equal(CollectionStatus.Open, row.Status);
        Assert.Null(row.ClosedAtUtc);
        Assert.Equal(due, row.DueAtUtc!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task PastDue_FutureDate_Open_AndTimerLeavesIt() // EC-028-4
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.PastDue, DateTime.UtcNow.AddDays(-2));

        using var response = await SendAsync(Reopen(_proUserId, ReopenPath(cid), JsonSerializer.Serialize(new { dueAt = DateTime.UtcNow.AddDays(1).ToString("O") })));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("open", (await JsonOf(response)).GetProperty("status").GetString());
        Assert.Equal("pastDue", PayloadString(Assert.Single(Envelopes()), "from"));

        var timer = new MarkCollectionsPastDueHandler(
            new CollectionDueStore(new WaDbContextFactory(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(_db.Database.GetConnectionString()).Options)),
            new RecordingPublisher(),
            new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, Encoding.UTF8.GetBytes("test-key")),
            NullLogger<MarkCollectionsPastDueHandler>.Instance, TimeProvider.System);
        var counts = await timer.RunAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(new CollectionDueCounts(0, 0), counts);
        Assert.Equal(CollectionStatus.Open, (await ReadAsync(cid)).Status);
    }

    [Fact]
    public async Task EmptyBody_Accepted()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");

        using var response = await SendAsync(Reopen(_proUserId, ReopenPath(cid), null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CollectionStatus.Open, (await ReadAsync(cid)).Status);
    }

    [Theory]
    [InlineData("not-a-date")]
    [InlineData("2020-01-01T00:00:00Z")]
    [InlineData("9999-12-31T22:59:59.999Z")] // grace end would overflow DateTime (T-028-03 review r1)
    [InlineData("9999-12-31T23:59:59-05:00")]
    public async Task BadDate_400FieldDueAt_NothingChanged(string dueAt)
    {
        await StartAsync(gateOn: true);
        var closedAt = DateTime.UtcNow.AddDays(-3);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.Closed, DateTime.UtcNow.AddDays(-10), closedAt);

        using var response = await SendAsync(Reopen(_proUserId, ReopenPath(cid), JsonSerializer.Serialize(new { dueAt })));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var err = await JsonOf(response);
        Assert.Equal("VALIDATION", err.GetProperty("code").GetString());
        Assert.Equal("dueAt", err.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(CollectionStatus.Closed, (await ReadAsync(cid)).Status);
        Assert.Empty(Envelopes());
    }

    [Fact]
    public async Task AlreadyOpen_200_NoEvent_DateUnchanged()
    {
        await StartAsync(gateOn: true);
        var due = DateTime.UtcNow.AddDays(5);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.Open, due);

        using var response = await SendAsync(Reopen(_proUserId, ReopenPath(cid), JsonSerializer.Serialize(new { dueAt = DateTime.UtcNow.AddDays(20).ToString("O") })));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("open", body.GetProperty("status").GetString());
        Assert.Equal(due, body.GetProperty("dueAt").GetDateTime().ToUniversalTime(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(due, (await ReadAsync(cid)).DueAtUtc!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Empty(Envelopes());
    }

    [Fact]
    public async Task TwoConcurrentCalls_OneEvent()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");

        var codes = await Task.WhenAll(SendAndDisposeAsync(Reopen(_proUserId, ReopenPath(cid), "{}")), SendAndDisposeAsync(Reopen(_proUserId, ReopenPath(cid), "{}")));

        Assert.All(codes, c => Assert.Equal(HttpStatusCode.OK, c));
        Assert.Single(Envelopes());
        Assert.Equal(CollectionStatus.Open, (await ReadAsync(cid)).Status);
    }

    [Fact]
    public async Task ReopenThreeTimes_ThreeEvents() // EC-028-5
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");

        for (var i = 0; i < 3; i++)
        {
            using var response = await SendAsync(Reopen(_proUserId, ReopenPath(cid), "{}"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await _db.Set<Collection>().Where(c => c.Id == cid)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CollectionStatus.Closed).SetProperty(c => c.ClosedAtUtc, (DateTime?)DateTime.UtcNow));
        }

        Assert.Equal(3, Envelopes().Count);
        Assert.All(Envelopes(), e => Assert.Equal("reopened", PayloadString(e, "reason")));
    }

    [Fact]
    public async Task ForeignUnknownMalformed_AllNotFound()
    {
        await StartAsync(gateOn: true);
        var foreignCid = await SeedCollectionAsync(_otherProUserId, "abcd2347");

        foreach (var segment in new[] { ReopenPath(foreignCid), ReopenPath(Guid.NewGuid()), "xyz" })
        {
            using var response = await SendAsync(Reopen(_proUserId, segment, "{}"));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("NOT_FOUND", (await JsonOf(response)).GetProperty("code").GetString());
        }

        Assert.Equal(CollectionStatus.Closed, (await ReadAsync(foreignCid)).Status);
        Assert.Empty(Envelopes());
    }

    [Fact]
    public async Task NoCookie_Unauthenticated()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");

        using var response = await SendAsync(Reopen(null, ReopenPath(cid), "{}"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task GateOff_FeatureDisabled()
    {
        await StartAsync(gateOn: false);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");

        using var response = await SendAsync(Reopen(_proUserId, ReopenPath(cid), "{}"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task FreeOwner_CanReopen() // D-23: no plan gate on writes
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_freeUserId, "abcd2345");

        using var response = await SendAsync(Reopen(_freeUserId, ReopenPath(cid), "{}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CollectionStatus.Open, (await ReadAsync(cid)).Status);
    }

    private async Task<HttpStatusCode> SendAndDisposeAsync(HttpRequestMessage request)
    {
        using var response = await SendAsync(request);
        return response.StatusCode;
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
