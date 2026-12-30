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
using wa.application.Limits;
using wa.application.Ports;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>US-040-01 (AC-040-1, EC-040-5, idempotency EC): POST /api/v1/orgs over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class OrganizationEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _businessUserId;
    private Guid _secondBusinessUserId;
    private Guid _proUserId;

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

        _businessUserId = await SeedUserAsync(Plan.BusinessCode, "org-admin@x.com");
        _secondBusinessUserId = await SeedUserAsync(Plan.BusinessCode, "org-admin2@x.com");
        _proUserId = await SeedUserAsync("pro", "org-pro@x.com");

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

    private async Task<Guid> SeedUserAsync(string planCode, string email)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == planCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Org User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private static string Cookie(Guid id)
    {
        // Forged wa.session cookie — same idiom as CreateCollectionEndpointTests.Post.
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    private static HttpRequestMessage Get(Guid userId, string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Cookie", Cookie(userId));
        return request;
    }

    private static HttpRequestMessage Post(Guid? userId, string body, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orgs")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (userId is { } id) request.Headers.Add("Cookie", Cookie(id));
        return request;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Create_ThenListMyOrgs_ShowsIt() // AC1 (US-040-01): the created org is listed on a later request
    {
        var created = await JsonOf(await _client!.SendAsync(Post(_businessUserId, """{"name":"Acme Files"}""", Guid.NewGuid().ToString("N"))));

        var response = await _client.SendAsync(Get(_businessUserId, "/api/v1/orgs"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await JsonOf(response)).GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        var item = items[0];
        Assert.Equal(created.GetProperty("id").GetString(), item.GetProperty("id").GetString());
        Assert.Equal(created.GetProperty("slug").GetString(), item.GetProperty("slug").GetString());
        Assert.Equal("Acme Files", item.GetProperty("name").GetString());
        Assert.Equal("business", item.GetProperty("plan").GetString());
        Assert.Equal("orgAdmin", item.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Business_Creates_AllRowsWritten_EventPublished() // AC-040-1
    {
        var response = await _client!.SendAsync(Post(_businessUserId, """{"name":"Acme Files"}""", Guid.NewGuid().ToString("N")));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonOf(response);
        var orgId = Guid.Parse(body.GetProperty("id").GetString()!);
        Assert.Equal("acme-files", body.GetProperty("slug").GetString());
        Assert.Equal("westeurope", body.GetProperty("region").GetString());
        Assert.Equal("business", body.GetProperty("plan").GetString());
        Assert.Equal("orgAdmin", body.GetProperty("role").GetString());

        var org = await _db.Set<Organization>().AsNoTracking().SingleAsync();
        Assert.Equal(orgId, org.Id);
        Assert.Equal("westeurope", org.Region);
        Assert.Equal("acme-files", org.Slug);
        Assert.Null(org.Subdomain);

        var ws = await _db.Set<Workspace>().AsNoTracking().SingleAsync();
        Assert.Equal(Workspace.GeneralName, ws.Name);
        Assert.Equal(org.PlanId, ws.PlanId);
        Assert.Equal(orgId, ws.OrganizationId);

        var member = await _db.Set<OrgMember>().AsNoTracking().SingleAsync();
        Assert.Equal(_businessUserId, member.AppUserId);
        Assert.Equal(OrgMemberRole.OrgAdmin, member.Role);
        Assert.NotNull(member.JoinedAtUtc);
        Assert.Null(member.LeftAtUtc);

        var audit = await _db.Set<OrgAuditEntry>().AsNoTracking().SingleAsync();
        Assert.Equal("org.created", audit.Action);
        Assert.Equal(orgId, audit.EntityId);
        Assert.Equal(_businessUserId, audit.ActorAppUserId);
        Assert.Null(audit.ActorEmail);
        Assert.NotEqual(default, audit.AtUtc);

        var user = await _db.Set<AppUser>().AsNoTracking().SingleAsync(u => u.Id == _businessUserId);
        Assert.Equal(orgId, user.PrimaryOrgId);

        var envelope = Assert.Single(_factory!.Publisher.Published);
        Assert.Equal(EventType.OrgCreated, envelope.Type);
    }

    [Fact]
    public async Task ProUser_Is403_NothingWritten()
    {
        var response = await _client!.SendAsync(Post(_proUserId, """{"name":"Acme"}"""));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("FORBIDDEN", (await JsonOf(response)).GetProperty("code").GetString());
        Assert.Equal(0, await _db.Set<Organization>().CountAsync());
    }

    [Fact]
    public async Task NoCookie_Is401()
    {
        var response = await _client!.SendAsync(Post(null, """{"name":"Acme"}"""));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SlugTaken_Is409_WithThreeFreeSuggestions() // EC-040-5
    {
        Assert.Equal(HttpStatusCode.Created, (await _client!.SendAsync(Post(_businessUserId, """{"name":"Acme","slug":"acme"}"""))).StatusCode);

        var response = await _client.SendAsync(Post(_secondBusinessUserId, """{"name":"Acme Two","slug":"acme"}"""));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("ORG_SLUG_TAKEN", body.GetProperty("code").GetString());
        var errors = body.GetProperty("errors").EnumerateArray().ToList();
        Assert.Equal(3, errors.Count);
        Assert.All(errors, e => Assert.Equal("slug", e.GetProperty("field").GetString()));
        var taken = await _db.Set<Organization>().AsNoTracking().Select(o => o.Slug).ToListAsync();
        Assert.All(errors, e => Assert.DoesNotContain(e.GetProperty("message").GetString(), taken));
        Assert.Equal(1, await _db.Set<Organization>().CountAsync());
    }

    [Fact]
    public async Task SameIdempotencyKey_ReplaysFirstResult_OneOrg()
    {
        var key = Guid.NewGuid().ToString("N");

        var first = await _client!.SendAsync(Post(_businessUserId, """{"name":"First Org"}""", key));
        var second = await _client.SendAsync(Post(_businessUserId, """{"name":"Second Org"}""", key));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal((await JsonOf(first)).GetProperty("id").GetString(), (await JsonOf(second)).GetProperty("id").GetString());
        Assert.Equal(1, await _db.Set<Organization>().CountAsync());
    }

    [Fact]
    public async Task SecondCreate_WithNewKey_Is403()
    {
        Assert.Equal(HttpStatusCode.Created, (await _client!.SendAsync(Post(_businessUserId, """{"name":"First Org"}""", Guid.NewGuid().ToString("N")))).StatusCode);

        var response = await _client.SendAsync(Post(_businessUserId, """{"name":"Other Org"}""", Guid.NewGuid().ToString("N")));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, await _db.Set<Organization>().CountAsync());
    }

    [Fact]
    public async Task OtherRegion_Is400_FieldRegion()
    {
        var response = await _client!.SendAsync(Post(_businessUserId, """{"name":"Acme","region":"eastus2"}"""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("region", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(0, await _db.Set<Organization>().CountAsync());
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
