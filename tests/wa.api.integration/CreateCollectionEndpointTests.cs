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
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Collections;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-025-01 (AC-025-1, AC-025-3 server half, AC-025-4, FR-025-4): POST /api/v1/collections and the public GET over a real host.
/// Fresh Azurite + SQL 2022 per fact (cold FlagsCache); the host starts after the feature.collect gate row is set.
/// </summary>
public class CreateCollectionEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private AzuriteContainer _azurite = null!;
    private MsSqlContainer _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _proUserId;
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

        _proUserId = await SeedUserAsync("pro", "collect-pro@x.com");
        _freeUserId = await SeedUserAsync(Plan.DefaultCode, "collect-free@x.com");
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
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Collect User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    /// <summary>Starts the host AFTER the gate row is set (the FlagsCache is cold per fact).</summary>
    private async Task StartAsync(bool gateOn, bool collideAlways = false)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Collect);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new TestFactory(collideAlways);
        _client = _factory.CreateClient();
    }

    private HttpRequestMessage Post(Guid? userId, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/collections")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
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

    private Task<int> RowCountAsync() => _db.Set<Collection>().AsNoTracking().CountAsync();

    [Fact]
    public async Task Pro_Creates_PublicGetAnswers200_EventRecorded() // AC-025-1
    {
        await StartAsync(gateOn: true);

        using var created = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Client onboarding\",\"description\":\"Send your ID and contract.\"}"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await JsonOf(created);
        var linkId = body.GetProperty("linkId").GetString()!;
        Assert.Equal(8, linkId.Length);

        var row = await _db.Set<Collection>().AsNoTracking().SingleAsync();
        Assert.Equal(_proUserId, row.OwnerAppUserId);
        Assert.Equal(CollectionStatus.Open, row.Status);
        Assert.Equal(linkId, row.LinkId);

        using var get = await _client.GetAsync($"/api/v1/public/collections/{linkId}"); // no cookie
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var pub = await JsonOf(get);
        Assert.Equal("Client onboarding", pub.GetProperty("title").GetString());
        Assert.Equal("Send your ID and contract.", pub.GetProperty("description").GetString());

        var envelope = Assert.Single(_factory!.Publisher.Published);
        Assert.Equal(EventType.CollectionCreated, envelope.Type);
    }

    [Fact]
    public async Task TwoCreates_GetDifferentLinks_EachResolvesToItsOwnTitle() // AC-025-3 (server half)
    {
        await StartAsync(gateOn: true);

        using var a = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Alpha\"}"));
        using var b = await _client.SendAsync(Post(_proUserId, "{\"title\":\"Beta\"}"));
        var linkA = (await JsonOf(a)).GetProperty("linkId").GetString()!;
        var linkB = (await JsonOf(b)).GetProperty("linkId").GetString()!;

        Assert.NotEqual(linkA, linkB);
        Assert.Equal("Alpha", (await JsonOf(await _client.GetAsync($"/api/v1/public/collections/{linkA}"))).GetProperty("title").GetString());
        Assert.Equal("Beta", (await JsonOf(await _client.GetAsync($"/api/v1/public/collections/{linkB}"))).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Free_Forbidden_NoRow() // AC-025-4
    {
        await StartAsync(gateOn: true);

        using var response = await _client!.SendAsync(Post(_freeUserId, "{\"title\":\"Nope\"}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("FORBIDDEN", (await JsonOf(response)).GetProperty("code").GetString());
        Assert.Equal(0, await RowCountAsync());
    }

    [Fact]
    public async Task NoCookie_Unauthenticated() // FR-025-4
    {
        await StartAsync(gateOn: true);

        using var response = await _client!.SendAsync(Post(null, "{\"title\":\"Nope\"}"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task GateOff_PostAndPublicGet_FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        using var post = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Nope\"}"));
        using var get = await _client.GetAsync("/api/v1/public/collections/abcd2345");

        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(post)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(get)).GetProperty("code").GetString());
        Assert.Equal(0, await RowCountAsync());
    }

    [Fact]
    public async Task TitleTooLong_Validation_AndUnknownLink_NotFound()
    {
        await StartAsync(gateOn: true);

        using var post = await _client!.SendAsync(Post(_proUserId, $"{{\"title\":\"{new string('a', Collection.TitleMaxLength + 1)}\"}}"));
        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
        var body = await JsonOf(post);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("title", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(0, await RowCountAsync());

        using var get = await _client.GetAsync("/api/v1/public/collections/abcd2345");
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(get)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task PublicGet_NoCookie_ExposesOnlyTitleDescriptionFieldSetupAndDueState() // AC-025-2 (server half)
    {
        await StartAsync(gateOn: true);

        using var created = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"Client onboarding\",\"description\":\"Line one\\nLine two\"}"));
        var linkId = (await JsonOf(created)).GetProperty("linkId").GetString()!;

        using var get = await _client.GetAsync($"/api/v1/public/collections/{linkId}"); // no cookie
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var pub = await JsonOf(get);
        Assert.Equal(["collectorName", "description", "dueAt", "full", "graceEndsAt", "limits", "requireEmail", "requireFiles", "requireName", "status", "title"], pub.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("Line one\nLine two", pub.GetProperty("description").GetString());
    }

    [Fact]
    public async Task DueDate_Future_StoredOpen_ExposedOnCreateAndPublicGet() // AC-025-1 with a due date
    {
        await StartAsync(gateOn: true);
        var due = DateTimeOffset.UtcNow.AddDays(30);

        using var created = await _client!.SendAsync(Post(_proUserId, $"{{\"title\":\"T\",\"dueAt\":\"{due:O}\"}}"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await JsonOf(created);
        Assert.Equal("open", body.GetProperty("status").GetString());
        Assert.Equal(due.UtcDateTime, body.GetProperty("dueAt").GetDateTimeOffset().UtcDateTime);
        var row = await _db.Set<Collection>().AsNoTracking().SingleAsync();
        Assert.Equal(due.UtcDateTime, row.DueAtUtc);
        Assert.Equal(CollectionStatus.Open, row.Status);

        using var get = await _client.GetAsync($"/api/v1/public/collections/{body.GetProperty("linkId").GetString()}");
        var pub = await JsonOf(get);
        Assert.Equal("open", pub.GetProperty("status").GetString());
        Assert.Equal(due.UtcDateTime, pub.GetProperty("dueAt").GetDateTimeOffset().UtcDateTime);
    }

    [Fact]
    public async Task DueDate_Past_StoredPastDue() // EC-025-4
    {
        await StartAsync(gateOn: true);
        var due = DateTimeOffset.UtcNow.AddDays(-1);

        using var created = await _client!.SendAsync(Post(_proUserId, $"{{\"title\":\"T\",\"dueAt\":\"{due:O}\"}}"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await JsonOf(created);
        Assert.Equal("pastDue", body.GetProperty("status").GetString());
        var row = await _db.Set<Collection>().AsNoTracking().SingleAsync();
        Assert.Equal(CollectionStatus.PastDue, row.Status);

        using var get = await _client.GetAsync($"/api/v1/public/collections/{body.GetProperty("linkId").GetString()}");
        var pub = await JsonOf(get);
        Assert.Equal("pastDue", pub.GetProperty("status").GetString());
        // US-028-01 (AC-028-1 server half): the grace end is the due instant plus the D-29 grace, from the one domain constant.
        Assert.Equal(due.UtcDateTime.AddDays(CollectionLifecycle.DueGraceDays), pub.GetProperty("graceEndsAt").GetDateTimeOffset().UtcDateTime);
    }

    [Fact]
    public async Task NoDueDate_OpenAndNullDueAt()
    {
        await StartAsync(gateOn: true);

        using var created = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"T\"}"));

        var body = await JsonOf(created);
        Assert.Equal("open", body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("dueAt").ValueKind);
        Assert.Null((await _db.Set<Collection>().AsNoTracking().SingleAsync()).DueAtUtc);

        using var get = await _client.GetAsync($"/api/v1/public/collections/{body.GetProperty("linkId").GetString()}");
        var publicBody = await JsonOf(get);
        Assert.Equal(JsonValueKind.Null, publicBody.GetProperty("dueAt").ValueKind); // US-068-03 EC-068-3.2: one due field, null without a date
        Assert.Equal(JsonValueKind.Null, publicBody.GetProperty("graceEndsAt").ValueKind); // FR-028-5: no due date, no grace end
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("9999-12-31T22:59:59.999Z")] // grace end would overflow DateTime (T-028-03 review r1)
    [InlineData("9999-12-31T23:59:59-05:00")]
    public async Task MalformedOrUnrepresentableDueDate_Validation_FieldDueAt_NoRow(string dueAt)
    {
        await StartAsync(gateOn: true);

        using var post = await _client!.SendAsync(Post(_proUserId, $"{{\"title\":\"T\",\"dueAt\":\"{dueAt}\"}}"));

        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
        var body = await JsonOf(post);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("dueAt", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(0, await RowCountAsync());
    }

    [Fact]
    public async Task Schema_DueIndexIsStatusThenDueAt() // US-025-04
    {
        const string sql = "SELECT c.name AS [Value] FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id WHERE i.name = 'IX_Collection_Due' AND i.object_id = OBJECT_ID('dbo.Collection') ORDER BY ic.key_ordinal";
        Assert.Equal(["Status", "DueAtUtc"], await _db.Database.SqlQueryRaw<string>(sql).ToListAsync());
    }

    [Fact]
    public async Task EmailRequired_StoredAndExposed() // US-025-03 AC 1 (server half)
    {
        await StartAsync(gateOn: true);

        using var created = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"T\",\"requireEmail\":true}"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await JsonOf(created);
        Assert.True(body.GetProperty("requireEmail").GetBoolean());
        var linkId = body.GetProperty("linkId").GetString()!;

        var row = await _db.Set<Collection>().AsNoTracking().SingleAsync();
        Assert.Equal((true, true, true), (row.RequireName, row.RequireEmail, row.RequireFiles));

        using var get = await _client.GetAsync($"/api/v1/public/collections/{linkId}");
        var pub = await JsonOf(get);
        Assert.True(pub.GetProperty("requireName").GetBoolean());
        Assert.True(pub.GetProperty("requireEmail").GetBoolean());
        Assert.True(pub.GetProperty("requireFiles").GetBoolean());
    }

    [Fact]
    public async Task NoToggles_DefaultsStored_AllFalseStoredAsFalse() // US-025-03 defaults + no store-default trap
    {
        await StartAsync(gateOn: true);

        using var a = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"A\"}"));
        var bodyA = await JsonOf(a);
        Assert.Equal((true, false, true), (bodyA.GetProperty("requireName").GetBoolean(), bodyA.GetProperty("requireEmail").GetBoolean(), bodyA.GetProperty("requireFiles").GetBoolean()));
        var linkA = bodyA.GetProperty("linkId").GetString()!;
        using var b = await _client.SendAsync(Post(_proUserId, "{\"title\":\"B\",\"requireName\":false,\"requireEmail\":false,\"requireFiles\":false}"));
        var bodyB = await JsonOf(b);
        Assert.Equal((false, false, false), (bodyB.GetProperty("requireName").GetBoolean(), bodyB.GetProperty("requireEmail").GetBoolean(), bodyB.GetProperty("requireFiles").GetBoolean()));
        var linkB = bodyB.GetProperty("linkId").GetString()!;

        var rowA = await _db.Set<Collection>().AsNoTracking().SingleAsync(c => c.LinkId == linkA);
        var rowB = await _db.Set<Collection>().AsNoTracking().SingleAsync(c => c.LinkId == linkB);
        Assert.Equal((true, false, true), (rowA.RequireName, rowA.RequireEmail, rowA.RequireFiles));
        Assert.Equal((false, false, false), (rowB.RequireName, rowB.RequireEmail, rowB.RequireFiles));

        using var get = await _client.GetAsync($"/api/v1/public/collections/{linkA}");
        var pub = await JsonOf(get);
        Assert.Equal((true, false, true), (pub.GetProperty("requireName").GetBoolean(), pub.GetProperty("requireEmail").GetBoolean(), pub.GetProperty("requireFiles").GetBoolean()));
    }

    [Fact]
    public async Task Schema_FieldSetupColumnsAreNotNullBit() // US-025-03
    {
        Assert.Equal("bit|NO", await ColumnShapeAsync("RequireName"));
        Assert.Equal("bit|NO", await ColumnShapeAsync("RequireEmail"));
        Assert.Equal("bit|NO", await ColumnShapeAsync("RequireFiles"));
    }

    [Fact]
    public async Task DoubleCollision_Returns500Internal_NoRowNoEvent() // EC-025-1
    {
        await StartAsync(gateOn: true, collideAlways: true);

        using var response = await _client!.SendAsync(Post(_proUserId, "{\"title\":\"T\"}"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("INTERNAL", body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("correlationId").GetString()));
        Assert.Equal(0, await RowCountAsync());
        Assert.Empty(_factory!.Publisher.Published);
    }

    [Fact]
    public async Task Schema_ColumnTypesMatchTheDdl() // FR-025-3
    {
        Assert.Equal("nvarchar(80)", await ColumnTypeAsync("Title"));
        Assert.Equal("nvarchar(500)", await ColumnTypeAsync("Description"));
        Assert.Equal("char(8)", await ColumnTypeAsync("LinkId"));
    }

    private async Task<string> ColumnShapeAsync(string column)
    {
        var sql = $"SELECT DATA_TYPE + '|' + IS_NULLABLE AS [Value] FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Collection' AND COLUMN_NAME = '{column}'";
        return Assert.Single(await _db.Database.SqlQueryRaw<string>(sql).ToListAsync());
    }

    private async Task<string> ColumnTypeAsync(string column)
    {
        var sql = $"SELECT DATA_TYPE + '(' + CAST(CHARACTER_MAXIMUM_LENGTH AS VARCHAR(10)) + ')' AS [Value] FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Collection' AND COLUMN_NAME = '{column}'";
        return Assert.Single(await _db.Database.SqlQueryRaw<string>(sql).ToListAsync());
    }

    private sealed class TestFactory(bool collideAlways = false) : WebApplicationFactory<Program>
    {
        public RecordingPublisher Publisher { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(Publisher);
                if (collideAlways)
                {
                    services.RemoveAll<ICollectionStore>();
                    services.AddSingleton<ICollectionStore>(new AlwaysCollidingStore());
                }
            });
        }
    }

    /// <summary>EC-025-1: every minted link id "already exists", so the handler's retry-once also collides.</summary>
    private sealed class AlwaysCollidingStore : ICollectionStore
    {
        public Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct) => Task.FromResult(true);

        public Task AddAsync(Collection collection, CancellationToken ct) =>
            throw new InvalidOperationException("AddAsync must not run after a double collision");

        public Task<CollectionReopening?> ReopenAsync(Guid ownerId, Guid collectionId, DateTime? newDueAtUtc, CancellationToken ct) => throw new NotSupportedException();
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
