using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MediatR;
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

/// <summary>US-039-01: shared host, seed data and SCIM request helpers for the SCIM user tests. Fresh Azurite + SQL 2022 per fact.</summary>
public abstract class ScimIntegrationBase : IAsyncLifetime
{
    protected const string TestSecret = "test-jwt-secret";
    protected const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private string _connString = null!;
    private ScimTestFactory? _factory;

    protected WaDbContext Seed { get; private set; } = null!;
    protected HttpClient Client { get; private set; } = null!;
    protected ScimTestFactory Host => _factory!;
    protected Guid AdminId { get; private set; }
    protected Guid OrgId { get; private set; }
    protected Guid OtherOrgId { get; private set; }
    protected string OrgSecret { get; private set; } = "";
    protected string OtherSecret { get; private set; } = "";

    /// <summary>Host factory that swaps the event publisher for a recording one.</summary>
    protected sealed class ScimTestFactory : WebApplicationFactory<Program>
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

    /// <summary>Records every published envelope.</summary>
    protected sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            lock (Published) Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }

    public async Task InitializeAsync()
    {
        _azurite = new SharedAzurite();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}").ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");
        Environment.SetEnvironmentVariable("Wa__Url__Api", "https://api.example.test");

        _sql = new SharedMsSql();
        await _sql.StartAsync();
        _connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", _connString);

        Seed = Db();
        await Seed.Database.MigrateAsync();
        AdminId = await SeedUserAsync("scim-admin@x.com");
        var otherAdmin = await SeedUserAsync("scim-other@x.com");
        OrgId = await SeedOrgAsync("acme-scim", AdminId);
        OtherOrgId = await SeedOrgAsync("other-scim", otherAdmin);

        _factory = new ScimTestFactory();
        Client = _factory.CreateClient();
        OrgSecret = await RotateAsync(OrgId, AdminId);
        OtherSecret = await RotateAsync(OtherOrgId, otherAdmin);
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        if (Seed is not null) await Seed.DisposeAsync();
        if (_sql is not null) await _sql.DisposeAsync();
        if (_azurite is not null) await _azurite.DisposeAsync();
    }

    /// <summary>Opens a fresh context, so reads never see tracked state.</summary>
    protected WaDbContext Db() => new(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(_connString).Options);

    protected async Task<Guid> SeedUserAsync(string email, bool confirmed = true, string? password = null)
    {
        var planId = await Seed.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        Seed.Set<AppUser>().Add(new AppUser
        {
            Id = id,
            Email = email,
            EmailConfirmed = confirmed,
            DisplayName = "Org User",
            PasswordHash = password,
            PlanId = planId,
            Theme = "system",
            CreatedAtUtc = DateTime.UtcNow
        });
        await Seed.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedOrgAsync(string slug, Guid admin)
    {
        var planId = await Seed.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var org = new Organization { Id = Guid.NewGuid(), Slug = slug, Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        Seed.Set<Organization>().Add(org);
        Seed.Set<OrgMember>().Add(new OrgMember { OrganizationId = org.Id, AppUserId = admin, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow });
        await Seed.SaveChangesAsync();
        return org.Id;
    }

    private async Task<string> RotateAsync(Guid orgId, Guid admin)
    {
        using var scope = _factory!.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RotateScimSecretCommand(orgId, admin, null))).Secret;
    }

    /// <summary>Forged session cookie, same idiom as the organization endpoint tests.</summary>
    protected static string SessionCookie(Guid id)
    {
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{id:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}";
    }

    /// <summary>Sends one SCIM request with a bearer secret.</summary>
    protected Task<HttpResponseMessage> ScimAsync(HttpMethod method, string path, string? body = null, string? secret = null, string slug = "acme-scim")
    {
        var request = new HttpRequestMessage(method, $"/scim/{slug}{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret ?? OrgSecret);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        return Client.SendAsync(request);
    }

    /// <summary>The SCIM create body for one address.</summary>
    protected static string UserBody(string userName, bool active = true, string? displayName = "Ada Lovelace", string? externalId = "ext-1") =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["schemas"] = new[] { UserSchema },
            ["userName"] = userName,
            ["externalId"] = externalId,
            ["displayName"] = displayName,
            ["name"] = new { givenName = "Ada", familyName = "Lovelace" },
            ["emails"] = new[] { new { type = "work", value = userName, primary = true } },
            ["active"] = active,
        });

    /// <summary>The SCIM PATCH body setting <c>active</c>.</summary>
    protected static string PatchActive(bool active) =>
        $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"Replace","path":"active","value":{{(active ? "true" : "false")}}}]}""";

    /// <summary>The SCIM PATCH body replacing the display name.</summary>
    protected static string PatchDisplayName(string name) =>
        $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"displayName","value":"{{name}}"}]}""";

    /// <summary>POSTs a user and returns its SCIM id.</summary>
    protected async Task<Guid> CreateAsync(string userName, string? secret = null, string slug = "acme-scim")
    {
        var r = await ScimAsync(HttpMethod.Post, "/Users", UserBody(userName), secret, slug);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return Guid.Parse(await IdOf(r));
    }

    protected const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    /// <summary>The SCIM create body of a group (US-039-02).</summary>
    protected static string GroupBody(string name, params Guid[] members) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["schemas"] = new[] { GroupSchema },
            ["displayName"] = name,
            ["externalId"] = "g-" + name,
            ["members"] = members.Select(m => new { value = m.ToString("D") }).ToArray(),
        });

    /// <summary>A PATCH body with one member operation (<c>add</c>, <c>replace</c> or <c>remove</c>) over the given ids.</summary>
    protected static string PatchMembers(string op, params Guid[] ids) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["schemas"] = new[] { "urn:ietf:params:scim:api:messages:2.0:PatchOp" },
            ["Operations"] = new[] { new Dictionary<string, object?> { ["op"] = op, ["path"] = "members", ["value"] = ids.Select(i => new { value = i.ToString("D") }).ToArray() } },
        });

    /// <summary>A PATCH body from raw operation JSON objects.</summary>
    protected static string PatchOps(params string[] operations) =>
        "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:PatchOp\"],\"Operations\":[" + string.Join(",", operations) + "]}";

    /// <summary>POSTs a group and returns its SCIM id.</summary>
    protected async Task<Guid> CreateGroupAsync(string name, Guid[]? members = null, string? secret = null, string slug = "acme-scim")
    {
        var r = await ScimAsync(HttpMethod.Post, "/Groups", GroupBody(name, members ?? []), secret, slug);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return Guid.Parse(await IdOf(r));
    }

    protected static async Task<string> IdOf(HttpResponseMessage r)
    {
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetString()!;
    }

    protected static async Task<JsonDocument> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync());
}
