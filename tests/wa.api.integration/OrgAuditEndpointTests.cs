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
using wa.application.Ports;
using wa.application.UseCases.Organizations;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>US-040-03 (AC-040-3, FR-040-6/7, EC-040-3/4/6, story ECs): the organization audit query (#56) and CSV export (#57) over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class OrgAuditEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _adminId;
    private Guid _memberId;
    private Guid _outsiderId;
    private Guid _orgId;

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

        _adminId = await SeedUserAsync("orga-admin@x.com");
        _memberId = await SeedUserAsync("orga-member@x.com");
        _outsiderId = await SeedUserAsync("orga-outsider@x.com");
        _orgId = await SeedOrgAsync();

        _factory = new TestFactory();
        _client = _factory.CreateClient();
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
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Org User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedOrgAsync()
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-audit", Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        _db.Set<OrgMember>().AddRange(
            new OrgMember { OrganizationId = org.Id, AppUserId = _adminId, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow },
            new OrgMember { OrganizationId = org.Id, AppUserId = _memberId, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return org.Id;
    }

    private static string Cookie(Guid id)
    {
        // Forged wa.session cookie - same idiom as OrganizationEndpointTests.Post.
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private static HttpRequestMessage Req(HttpMethod method, string url, Guid? userId, string? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (userId is { } id) request.Headers.Add("Cookie", Cookie(id));
        return request;
    }

    private static readonly DateTime Base = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    private Task<HttpResponseMessage> Get(Guid? caller, string path) =>
        _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/orgs/{_orgId}/audit{path}", caller));

    private Task SeedRowAsync(DateTime at, Guid? actorId, string? actorEmail, string action, string entityType, Guid? entityId, string? details = null) =>
        _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) VALUES ({_orgId}, {actorId}, {actorEmail}, {action}, {entityType}, {entityId}, NULL, {at}, {details})");

    private Task SeedBulkAsync(int n) =>
        _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) SELECT TOP ({n}) {_orgId}, {_adminId}, NULL, 'org.created', 'organization', NULL, NULL, DATEADD(SECOND, -ROW_NUMBER() OVER (ORDER BY (SELECT NULL)), SYSUTCDATETIME()), NULL FROM sys.all_objects a CROSS JOIN sys.all_objects b");

    private sealed record Seed(int Index, DateTime At, Guid? ActorId, string? ActorEmail, string Action, Guid EntityId);

    // 100 rows, one hour apart: actor round-robin admin / member / system / scim, three actions.
    private async Task<List<Seed>> Seed100Async()
    {
        string[] actions = ["org.member.invited", "org.member.joined", "org.created"];
        var seeds = new List<Seed>();
        for (var i = 0; i < 100; i++)
        {
            var (actor, email) = (i % 4) switch { 0 => ((Guid?)_adminId, (string?)null), 1 => (_memberId, null), 2 => (null, "system"), _ => (null, "scim:acme-audit") };
            var seed = new Seed(i, Base.AddHours(i), actor, email, actions[i % 3], new Guid(i + 1, 0, 0, new byte[8]));
            seeds.Add(seed);
            await SeedRowAsync(seed.At, seed.ActorId, seed.ActorEmail, seed.Action, "org_member", seed.EntityId);
        }
        return seeds;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<string> CodeOf(HttpResponseMessage r) => (await JsonOf(r)).GetProperty("code").GetString()!;

    private Task<int> AuditCount(string action) => _db.Set<OrgAuditEntry>().AsNoTracking().CountAsync(a => a.OrganizationId == _orgId && a.Action == action);

    private static async Task<string> Text(HttpResponseMessage r) => Encoding.UTF8.GetString((await r.Content.ReadAsByteArrayAsync())[3..]);

    [Fact]
    public async Task Filter_ByActorAndDateRange_OnlyMatching_NewestFirst() // AC-040-3
    {
        var seeds = await Seed100Async();
        var expected = seeds.Where(s => s.ActorId == _memberId && s.At >= new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc) && s.At < new DateTime(2026, 3, 4, 0, 0, 0, DateTimeKind.Utc))
            .OrderByDescending(s => s.At).Select(s => s.EntityId.ToString("n")).ToList();
        Assert.NotEmpty(expected);

        var got = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var response = await Get(_adminId, $"?actor={_memberId:n}&from=2026-03-02&to=2026-03-03&limit=3" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await JsonOf(response);
            got.AddRange(body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("entityId").GetString()!));
            cursor = body.GetProperty("nextCursor").GetString();
            pages++;
        } while (cursor is not null && pages < 50);

        Assert.Equal(expected, got);
        Assert.Equal((expected.Count + 2) / 3, pages);
    }

    [Fact]
    public async Task Query_ItemShape_And_DefaultPageSize()
    {
        await Seed100Async();

        var body = await JsonOf(await Get(_adminId, ""));

        Assert.Equal(25, body.GetProperty("items").GetArrayLength());
        Assert.NotEqual(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
        var first = body.GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Number, first.GetProperty("id").ValueKind);
        Assert.EndsWith("Z", first.GetProperty("atUtc").GetString());
        Assert.Equal("orga-admin@x.com", (await JsonOf(await Get(_adminId, "?actor=" + _adminId.ToString("n") + "&limit=1"))).GetProperty("items")[0].GetProperty("actorEmail").GetString());
    }

    [Fact]
    public async Task Export_SameFilter_ExactlyThoseRows_BomCrlf_AndAudited() // AC-040-3
    {
        var seeds = await Seed100Async();
        var expected = seeds.Where(s => s.ActorId == _memberId && s.At >= new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc) && s.At < new DateTime(2026, 3, 4, 0, 0, 0, DateTimeKind.Utc))
            .OrderByDescending(s => s.At).Select(s => s.EntityId.ToString("n")).ToList();

        var response = await Get(_adminId, $"/export.csv?actor={_memberId:n}&from=2026-03-02&to=2026-03-03");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("text/csv", response.Content.Headers.ContentType!.ToString());
        Assert.Equal("audit-acme-audit-2026-03-02_2026-03-03.csv", response.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n");
        Assert.Equal(OrgAuditCsv.Header, lines[0]);
        Assert.Equal(string.Empty, lines[^1]);
        Assert.Equal(expected, lines[1..^1].Select(l => l.Split(',')[4]).ToList());

        var audit = await _db.Set<OrgAuditEntry>().AsNoTracking().SingleAsync(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.AuditExportedAction);
        Assert.Equal(_adminId, audit.ActorAppUserId);
        Assert.Equal(expected.Count, JsonDocument.Parse(audit.DetailsJson!).RootElement.GetProperty("rows").GetInt32());
        var logged = await JsonOf(await Get(_adminId, "?action=org.audit"));
        Assert.Equal(1, logged.GetProperty("items").GetArrayLength());
        Assert.Equal(_adminId.ToString("n"), logged.GetProperty("items")[0].GetProperty("actorId").GetString());
    }

    [Fact]
    public async Task ScimAndSystemActors_AreFilterable() // EC-040-3
    {
        await Seed100Async();

        foreach (var (query, email) in new[] { ("scim:acme-audit", "scim:acme-audit"), ("SYSTEM", "system") })
        {
            var body = await JsonOf(await Get(_adminId, $"?actor={Uri.EscapeDataString(query)}&limit=25"));
            var items = body.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(25, items.Count);
            Assert.All(items, i =>
            {
                Assert.Equal(JsonValueKind.Null, i.GetProperty("actorId").ValueKind);
                Assert.Equal(email, i.GetProperty("actorEmail").GetString());
            });
        }

        var csv = await Text(await Get(_adminId, "/export.csv?actor=scim:acme-audit"));
        Assert.Contains(",scim:acme-audit,", csv);
    }

    [Fact]
    public async Task Export_NoRows_200_HeaderOnly() // EC-040-4
    {
        await Seed100Async();

        var response = await Get(_adminId, "/export.csv?entityType=nothing_like_this");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal(OrgAuditCsv.Header + "\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }

    [Fact]
    public async Task Export_10000Rows_200_Then10001_406_WithCount() // FR-040-7
    {
        await SeedBulkAsync(OrgAuditEntry.ExportMaxRows);

        var ok = await Get(_adminId, "/export.csv");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var lines = (await Text(ok)).Split("\r\n");
        Assert.Equal(OrgAuditEntry.ExportMaxRows + 2, lines.Length); // header + rows + trailing empty; the export's own row is not in the file
        Assert.DoesNotContain(lines, l => l.Contains(OrgAuditEntry.AuditExportedAction));
        Assert.Equal(1, await AuditCount(OrgAuditEntry.AuditExportedAction));

        // The export's own audit row is the 10 001st row of the organization.
        var tooLarge = await Get(_adminId, "/export.csv");

        Assert.Equal(HttpStatusCode.NotAcceptable, tooLarge.StatusCode);
        Assert.Equal("AUDIT_EXPORT_TOO_LARGE", await CodeOf(tooLarge));
        var error = (await JsonOf(tooLarge)).GetProperty("errors")[0];
        Assert.Equal("rows", error.GetProperty("field").GetString());
        Assert.Equal("10001", error.GetProperty("message").GetString());
        Assert.Equal(1, await AuditCount(OrgAuditEntry.AuditExportedAction));
    }

    [Fact]
    public async Task ExportAuditRow_AtUtc_IsDatabaseClock() // EC-040-6
    {
        var before = (await _db.Database.SqlQueryRaw<DateTime>("SELECT SYSUTCDATETIME() AS [Value]").ToListAsync()).Single();

        Assert.Equal(HttpStatusCode.OK, (await Get(_adminId, "/export.csv")).StatusCode);

        var after = (await _db.Database.SqlQueryRaw<DateTime>("SELECT SYSUTCDATETIME() AS [Value]").ToListAsync()).Single();
        var at = (await _db.Set<OrgAuditEntry>().AsNoTracking().SingleAsync(a => a.Action == OrgAuditEntry.AuditExportedAction)).AtUtc;
        Assert.InRange(at, before, after);
    }

    [Fact]
    public async Task Csv_DetailsAlwaysQuoted_EmbeddedNewlinePreserved() // story EC: RFC 4180
    {
        await SeedRowAsync(Base, _adminId, null, "org.created", "csv_test", Guid.NewGuid(), "{\"a\":\"x,y\",\"n\":\"l1\nl2\"}");

        var csv = await Text(await Get(_adminId, "/export.csv?entityType=csv_test"));

        Assert.EndsWith(",\"{\"\"a\"\":\"\"x,y\"\",\"\"n\"\":\"\"l1\nl2\"\"}\"\r\n", csv);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/export.csv")]
    public async Task Access_Member403_Outsider404_NoCookie401(string path)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(_memberId, path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(_outsiderId, path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(null, path)).StatusCode);
        Assert.Equal(0, await AuditCount(OrgAuditEntry.AuditExportedAction));
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=26")]
    [InlineData("?limit=abc")]
    [InlineData("?cursor=garbage!")]
    [InlineData("?from=not-a-date")]
    [InlineData("?from=2026-03-05&to=2026-03-04")]
    [InlineData("/export.csv?from=not-a-date")]
    public async Task BadInput_400_Validation(string path)
    {
        var response = await Get(_adminId, path);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION", await CodeOf(response));
        Assert.Equal(0, await AuditCount(OrgAuditEntry.AuditExportedAction));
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
