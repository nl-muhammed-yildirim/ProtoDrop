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
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>T-040-01-04: rename organization (#58) over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class OrganizationRenameEndpointTests : IAsyncLifetime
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

        _adminId = await SeedUserAsync("ren-admin@x.com");
        _memberId = await SeedUserAsync("ren-member@x.com");
        _outsiderId = await SeedUserAsync("ren-outsider@x.com");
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
        var org = new Organization { Id = Guid.NewGuid(), Slug = "acme-ren", Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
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

    private Task<HttpResponseMessage> Patch(Guid? caller, string body, Guid? orgId = null) =>
        _client!.SendAsync(Req(HttpMethod.Patch, $"/api/v1/orgs/{orgId ?? _orgId}", caller, body));

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private Task<Organization> Org() => _db.Set<Organization>().AsNoTracking().SingleAsync(o => o.Id == _orgId);

    private Task<List<OrgAuditEntry>> UpdatedAudits() =>
        _db.Set<OrgAuditEntry>().AsNoTracking().Where(a => a.OrganizationId == _orgId && a.Action == OrgAuditEntry.OrgUpdatedAction).OrderBy(a => a.Id).ToListAsync();

    private async Task<string> ListedName(Guid caller)
    {
        var response = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/orgs", caller));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await JsonOf(response)).GetProperty("items").EnumerateArray().ToList();
        return Assert.Single(items).GetProperty("name").GetString()!;
    }

    [Fact]
    public async Task Rename_200_ListShowsNewName_OneAuditRow() // AC1
    {
        var response = await Patch(_adminId, """{"name":"  Acme Labs 🚀 "}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal("Acme Labs 🚀", json.GetProperty("name").GetString());
        Assert.Equal("orgAdmin", json.GetProperty("role").GetString());
        Assert.Equal("westeurope", json.GetProperty("region").GetString());
        Assert.Equal("Acme Labs 🚀", (await Org()).Name);
        Assert.Equal("Acme Labs 🚀", await ListedName(_adminId));
        Assert.Equal("Acme Labs 🚀", await ListedName(_memberId));
        var audit = Assert.Single(await UpdatedAudits());
        Assert.Equal(OrgAuditEntry.OrganizationEntityType, audit.EntityType);
        Assert.Equal(_orgId, audit.EntityId);
        Assert.Equal(_adminId, audit.ActorAppUserId);
        var changed = JsonDocument.Parse(audit.DetailsJson!).RootElement.GetProperty("changed").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(["name"], changed);
        Assert.DoesNotContain("Acme", audit.DetailsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Labs", audit.DetailsJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SameName_200_NoAudit()
    {
        Assert.Equal(HttpStatusCode.OK, (await Patch(_adminId, """{"name":"Brand"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Patch(_adminId, """{"name":"Brand"}""")).StatusCode);

        Assert.Single(await UpdatedAudits());
    }

    [Fact]
    public async Task NoCookie401_Member403_Outsider404_NothingChanges() // AC2
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Patch(null, """{"name":"X"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Patch(_memberId, """{"name":"X"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Patch(_memberId, """{"name":"X","region":"eastus"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Patch(_outsiderId, """{"name":"X"}""")).StatusCode);

        Assert.Equal("Acme", (await Org()).Name);
        Assert.Empty(await UpdatedAudits());
    }

    [Theory]
    [InlineData("""{"name":"New","region":"eastus"}""")]
    [InlineData("""{"name":"New","region":"westeurope"}""")]
    [InlineData("""{"region":null}""")]
    [InlineData("""{"name":"","region":"eastus"}""")]
    public async Task Region_409_NothingChanges(string body) // AC3
    {
        var response = await Patch(_adminId, body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal("RESIDENCY_IMMUTABLE", json.GetProperty("code").GetString());
        Assert.Equal("region", json.GetProperty("errors")[0].GetProperty("field").GetString());
        var org = await Org();
        Assert.Equal("Acme", org.Name);
        Assert.Equal("westeurope", org.Region);
        Assert.Empty(await UpdatedAudits());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"name":"   "}""")]
    [InlineData("""{"name":null}""")]
    [InlineData("TOO_LONG")]
    public async Task InvalidName_400_NothingChanges(string body)
    {
        if (body == "TOO_LONG") body = $$"""{"name":"{{new string('a', Organization.NameMaxLength + 1)}}"}""";

        var response = await Patch(_adminId, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("name", (await JsonOf(response)).GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal("Acme", (await Org()).Name);
        Assert.Empty(await UpdatedAudits());
    }

    [Fact]
    public async Task UnknownOrg_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Patch(_adminId, """{"name":"X"}""", Guid.NewGuid())).StatusCode);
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
