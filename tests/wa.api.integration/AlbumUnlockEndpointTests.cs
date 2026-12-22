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
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-034-02 (AC-034-2): the public album password gate and POST /api/v1/public/albums/{linkId}/unlock over a real host.
/// Fresh Azurite + SQL 2022 per fact (cold FlagsCache); the host starts after the feature.albums gate row is set.
/// </summary>
public class AlbumUnlockEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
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

        _proUserId = await SeedUserAsync("pro", "unlock-pro@x.com");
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
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Album User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    /// <summary>Starts the host AFTER the gate row is set (the FlagsCache is cold per fact).</summary>
    private async Task StartAsync(bool gateOn)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Albums);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }

    private HttpRequestMessage Req(HttpMethod method, string url, Guid? userId, string? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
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

    private HttpRequestMessage Post(Guid? userId, string body) => Req(HttpMethod.Post, "/api/v1/albums", userId, body);

    private async Task<string> CreateAsync(string title, string? password)
    {
        var body = JsonSerializer.Serialize(new { title, password });
        using var created = await _client!.SendAsync(Post(_proUserId, body));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await JsonOf(created)).GetProperty("linkId").GetString()!;
    }

    private Task<HttpResponseMessage> UnlockAsync(string linkId, string body) =>
        _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/public/albums/{linkId}/unlock", null, body));

    private async Task<string> TokenAsync(string linkId, string password)
    {
        using var response = await UnlockAsync(linkId, JsonSerializer.Serialize(new { password }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonOf(response)).GetProperty("token").GetString()!;
    }

    private async Task<JsonElement> PublicAsync(string linkId, string? token = null)
    {
        using var response = await _client!.GetAsync($"/api/v1/public/albums/{linkId}" + (token is null ? "" : $"?t={Uri.EscapeDataString(token)}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonOf(response);
    }

    private static void AssertGated(JsonElement album)
    {
        Assert.True(album.GetProperty("passwordRequired").GetBoolean());
        Assert.Equal(JsonValueKind.Null, album.GetProperty("title").ValueKind);
        Assert.Equal(["passwordRequired", "status", "title"], album.EnumerateObject().Select(p => p.Name).Order().ToArray());
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.False(body.TryGetProperty("token", out _));
    }

    [Fact]
    public async Task Gated_ThenRightPassword_TokenOpensTheAlbum() // AC-034-2
    {
        await StartAsync(gateOn: true);
        var linkId = await CreateAsync("Holiday 2026", "s3cret-pass");

        AssertGated(await PublicAsync(linkId));

        using var unlock = await UnlockAsync(linkId, "{\"password\":\"s3cret-pass\"}");
        Assert.Equal(HttpStatusCode.OK, unlock.StatusCode);
        var body = await JsonOf(unlock);
        Assert.Equal(["token"], body.EnumerateObject().Select(p => p.Name).ToArray());

        var open = await PublicAsync(linkId, body.GetProperty("token").GetString());
        Assert.False(open.GetProperty("passwordRequired").GetBoolean());
        Assert.Equal("Holiday 2026", open.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("wrong-pass")]
    [InlineData("S3CRET-PASS")]
    public async Task WrongPassword_Unauthorized(string attempt)
    {
        await StartAsync(gateOn: true);
        var linkId = await CreateAsync("Holiday", "s3cret-pass");

        using var response = await UnlockAsync(linkId, JsonSerializer.Serialize(new { password = attempt }));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "WRONG_PASSWORD");
    }

    [Fact]
    public async Task TokenOfAnotherAlbum_OrJunk_StaysGated()
    {
        await StartAsync(gateOn: true);
        var a = await CreateAsync("A", "s3cret-pass");
        var b = await CreateAsync("B", "s3cret-pass");
        var tokenA = await TokenAsync(a, "s3cret-pass");

        AssertGated(await PublicAsync(b, tokenA));
        AssertGated(await PublicAsync(b, "junk"));
    }

    [Fact]
    public async Task EmptyBody_Validation()
    {
        await StartAsync(gateOn: true);
        var linkId = await CreateAsync("Holiday", "s3cret-pass");

        using var response = await UnlockAsync(linkId, "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("password", body.GetProperty("errors")[0].GetProperty("field").GetString());
    }

    [Fact]
    public async Task OpenAlbum_NotGated_UnlockIsNotFound()
    {
        await StartAsync(gateOn: true);
        var linkId = await CreateAsync("Open", null);

        var album = await PublicAsync(linkId);
        Assert.False(album.GetProperty("passwordRequired").GetBoolean());
        Assert.Equal("Open", album.GetProperty("title").GetString());

        using var response = await UnlockAsync(linkId, "{\"password\":\"x\"}");
        await AssertProblemAsync(response, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    [Fact]
    public async Task MalformedOrUnknownLink_NotFound()
    {
        await StartAsync(gateOn: true);

        foreach (var linkId in new[] { "NOPE", "abcd2345" })
        {
            using var response = await UnlockAsync(linkId, "{\"password\":\"x\"}");
            await AssertProblemAsync(response, HttpStatusCode.NotFound, "NOT_FOUND");
        }
    }

    [Fact]
    public async Task GateOff_Unlock_FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        using var response = await UnlockAsync("abcd2345", "{\"password\":\"x\"}");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "FEATURE_DISABLED");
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
