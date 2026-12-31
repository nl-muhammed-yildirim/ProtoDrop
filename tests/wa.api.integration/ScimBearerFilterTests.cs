using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using wa.api.Endpoints;
using wa.application.UseCases.Organizations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Testcontainers.Azurite;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>T-039-03: the SCIM bearer filter on the real host DI and SQL (EC-039-3) over a real host. Fresh Azurite + SQL 2022 per fact.</summary>
public class ScimBearerFilterTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";
    private const string ClientGuid = "ABCDEF01-2345-6789-ABCD-EF0123456789";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;
    private Guid _adminId;
    private Guid _memberId;
    private Guid _otherAdminId;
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
        Environment.SetEnvironmentVariable("Wa__Url__Api", "https://api.example.test");

        _sql = new SharedMsSql();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        _adminId = await SeedUserAsync("scim-admin@x.com");
        _memberId = await SeedUserAsync("scim-member@x.com");
        _otherAdminId = await SeedUserAsync("scim-other@x.com");
        _orgId = await SeedOrgAsync("acme-scim", _adminId, _memberId);
        await SeedOrgAsync("other-scim", _otherAdminId, null);

        _factory = new WebApplicationFactory<Program>();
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

    private async Task<Guid> SeedOrgAsync(string slug, Guid admin, Guid? member)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == Plan.BusinessCode).Select(p => p.Id).FirstAsync();
        var org = new Organization { Id = Guid.NewGuid(), Slug = slug, Name = "Acme", PlanId = planId, Region = "westeurope", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Organization>().Add(org);
        _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = org.Id, AppUserId = admin, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = DateTime.UtcNow });
        if (member is { } m) _db.Set<OrgMember>().Add(new OrgMember { OrganizationId = org.Id, AppUserId = m, Role = OrgMemberRole.Member, JoinedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return org.Id;
    }

    private async Task<string> RotateAsync()
    {
        using var scope = _factory!.Services.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RotateScimSecretCommand(_orgId, _adminId, null));
        return r.Secret;
    }

    private async Task RevokeAsync(bool previousOnly)
    {
        using var scope = _factory!.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RevokeScimSecretCommand(_orgId, _adminId, previousOnly, null));
    }

    private async Task<(bool NextCalled, DefaultHttpContext Http, string Body)> Run(string slug, string? authorization)
    {
        using var scope = _factory!.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.RouteValues["orgSlug"] = slug;
        if (authorization is not null) http.Request.Headers.Authorization = authorization;
        http.Response.Body = new MemoryStream();
        var called = false;
        await new ScimBearerFilter().InvokeAsync(EndpointFilterInvocationContext.Create(http), _ =>
        {
            called = true;
            return ValueTask.FromResult<object?>(Results.Ok());
        });
        http.Response.Body.Position = 0;
        return (called, http, await new StreamReader(http.Response.Body).ReadToEndAsync());
    }

    /// <summary>The rejected time is written in the background, so read until it shows up (10 s at most).</summary>
    private async Task<DateTime?> WaitForRejectedAtAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            var at = (await _db.Set<Organization>().AsNoTracking().FirstAsync(o => o.Id == _orgId)).ScimLastRejectedAtUtc;
            if (at is not null || attempt == 100) return at;
            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }
    }

    private static void AssertScim401((bool NextCalled, DefaultHttpContext Http, string Body) r)
    {
        Assert.False(r.NextCalled);
        Assert.Equal(401, r.Http.Response.StatusCode);
        Assert.Equal("Bearer", r.Http.Response.Headers.WWWAuthenticate.ToString());
        Assert.StartsWith("application/scim+json", r.Http.Response.ContentType);
        var json = JsonDocument.Parse(r.Body).RootElement;
        Assert.Equal("urn:ietf:params:scim:api:messages:2.0:Error", json.GetProperty("schemas")[0].GetString());
        Assert.Equal("401", json.GetProperty("status").GetString());
        Assert.StartsWith("SCIM_UNAUTHORIZED", json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task ValidSecret_CallsNext_AndSetsOrgIdItem()
    {
        var secret = await RotateAsync();

        var r = await Run("acme-scim", "Bearer " + secret);

        Assert.True(r.NextCalled);
        Assert.Equal(_orgId, r.Http.Items[ScimBearerFilter.OrgIdKey]);
    }

    [Fact]
    public async Task PreviousSecret_StillWorks_InGrace()
    {
        var old = await RotateAsync();
        await RotateAsync();

        Assert.True((await Run("acme-scim", "Bearer " + old)).NextCalled);
    }

    [Fact]
    public async Task Revoked_Wrong_Missing_UnknownSlug_Give401ScimError()
    {
        var secret = await RotateAsync();
        Assert.False((await Run("acme-scim", "Bearer scim_" + new string('0', 64))).NextCalled);
        AssertScim401(await Run("acme-scim", "Bearer scim_" + new string('0', 64)));
        AssertScim401(await Run("acme-scim", null));
        AssertScim401(await Run("no-such-org", "Bearer " + secret));
        await RevokeAsync(previousOnly: false);
        AssertScim401(await Run("acme-scim", "Bearer " + secret));
        Assert.NotNull(await WaitForRejectedAtAsync());
    }
}
