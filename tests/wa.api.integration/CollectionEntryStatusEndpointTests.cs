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
/// US-027-03 (FR-027-3, AC-027-4, EC-027-3, EC-029-2), US-029-01 (AC-029-1): PATCH /api/v1/collections/{id}/entries/{entryId} over a real host.
/// Fresh Azurite + SQL 2022 per fact; the host starts after the feature.collect gate row is set.
/// </summary>
public class CollectionEntryStatusEndpointTests : IAsyncLifetime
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

        _proUserId = await SeedUserAsync("pro", "status-pro@x.com");
        _otherProUserId = await SeedUserAsync("pro", "status-other@x.com");
        _freeUserId = await SeedUserAsync(Plan.DefaultCode, "status-free@x.com");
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
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Status User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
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

    private async Task<Guid> SeedCollectionAsync(Guid ownerId, string linkId, byte status = CollectionStatus.Open)
    {
        var c = new Collection
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = ownerId,
            Title = "Client onboarding",
            LinkId = linkId,
            Status = status,
            CreatedAtUtc = DateTime.UtcNow,
            RequireName = true,
            RequireEmail = false,
            RequireFiles = true
        };
        _db.Set<Collection>().Add(c);
        await _db.SaveChangesAsync();
        return c.Id;
    }

    private async Task<Guid> SeedEntryAsync(Guid collectionId, byte status, string? email = "maria@x.com", DateTime? doneAtUtc = null)
    {
        var e = new CollectionEntry
        {
            Id = Guid.NewGuid(),
            CollectionId = collectionId,
            SenderName = "Maria",
            SenderEmail = email,
            FileCount = 1,
            SizeBytes = 10,
            Status = status,
            DoneAtUtc = doneAtUtc,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-1)
        };
        _db.Set<CollectionEntry>().Add(e);
        await _db.SaveChangesAsync();
        return e.Id;
    }

    private async Task<CollectionEntry> ReadEntryAsync(Guid entryId) =>
        await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync(e => e.Id == entryId);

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

    private static HttpRequestMessage Patch(Guid? userId, string path, string? json) => Request(HttpMethod.Patch, userId, path, json);

    private static string Body(string status) => $"{{\"status\":\"{status}\"}}";

    private static string EntryPath(Guid collectionId, Guid entryId) => $"/api/v1/collections/{collectionId:N}/entries/{entryId:N}";

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => await _client!.SendAsync(request);

    private List<EventEnvelope> Envelopes()
    {
        lock (_factory!.Publisher.Published) return [.. _factory.Publisher.Published];
    }

    private static string[] PayloadKeys(EventEnvelope env)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        return doc.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray();
    }

    private static string PayloadString(EventEnvelope env, string key)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        return doc.RootElement.GetProperty(key).GetString()!;
    }

    [Fact]
    public async Task ReceivedEntry_Declined_ChipStatusAndEventPublished() // AC-027-4
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);

        using var response = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body("declined")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal(eid.ToString("n"), body.GetProperty("id").GetString());
        Assert.Equal("declined", body.GetProperty("status").GetString());
        var row = await ReadEntryAsync(eid);
        Assert.Equal(CollectionEntryStatus.Declined, row.Status);
        Assert.Null(row.DoneAtUtc);

        var env = Assert.Single(Envelopes());
        Assert.Equal(EventType.CollectionEntryStatusChanged, env.Type);
        Assert.Equal(eid.ToString("n"), env.PartitionKey);
        Assert.Equal(["collectionId", "entryId", "from", "to"], PayloadKeys(env));
        Assert.Equal("received", PayloadString(env, "from"));
        Assert.Equal("declined", PayloadString(env, "to"));

        using var list = await SendAsync(Request(HttpMethod.Get, _proUserId, $"/api/v1/collections/{cid:N}/entries"));
        var items = (await JsonOf(list)).GetProperty("items");
        Assert.Equal("declined", items[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task DeclinedEntry_ReAccepted() // EC-027-3
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Declined);

        using var response = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body("accepted")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CollectionEntryStatus.Accepted, (await ReadEntryAsync(eid)).Status);
        var env = Assert.Single(Envelopes());
        Assert.Equal("declined", PayloadString(env, "from"));
        Assert.Equal("accepted", PayloadString(env, "to"));
    }

    [Fact]
    public async Task Done_IsTerminal_ThenAcceptAndDeclineRejected() // FR-029-1 server half
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);
        var before = DateTime.UtcNow.AddSeconds(-1);

        using var done = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body("done")));

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        var doneRow = await ReadEntryAsync(eid);
        Assert.Equal(CollectionEntryStatus.Done, doneRow.Status);
        Assert.NotNull(doneRow.DoneAtUtc);
        Assert.True(doneRow.DoneAtUtc >= before);

        foreach (var target in new[] { "accepted", "declined" })
        {
            using var response = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body(target)));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var err = await JsonOf(response);
            Assert.Equal("VALIDATION", err.GetProperty("code").GetString());
            Assert.Equal("status", err.GetProperty("errors")[0].GetProperty("field").GetString());
        }

        var after = await ReadEntryAsync(eid);
        Assert.Equal(CollectionEntryStatus.Done, after.Status);
        Assert.Equal(doneRow.DoneAtUtc, after.DoneAtUtc);
        Assert.Single(Envelopes());
    }

    [Theory]
    [InlineData(CollectionEntryStatus.Received, "received")]
    [InlineData(CollectionEntryStatus.Accepted, "accepted")]
    [InlineData(CollectionEntryStatus.Declined, "declined")]
    public async Task WorkingEntry_MarkedDone_TerminalWithDoneAtUtc(byte from, string fromWire) // AC-029-1 server half, US-029-01 alt flows
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, from);
        var before = DateTime.UtcNow.AddSeconds(-1);

        using var response = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body("done")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("done", (await JsonOf(response)).GetProperty("status").GetString());
        var row = await ReadEntryAsync(eid);
        Assert.Equal(CollectionEntryStatus.Done, row.Status);
        Assert.NotNull(row.DoneAtUtc);
        Assert.True(row.DoneAtUtc >= before);
        var env = Assert.Single(Envelopes());
        Assert.Equal(fromWire, PayloadString(env, "from"));
        Assert.Equal("done", PayloadString(env, "to"));

        using var again = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body("accepted")));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal(CollectionEntryStatus.Done, (await ReadEntryAsync(eid)).Status);
    }

    [Fact]
    public async Task SameStatus_NoOp_NoEvent()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var accepted = await SeedEntryAsync(cid, CollectionEntryStatus.Accepted);
        var doneAt = DateTime.UtcNow.AddMinutes(-5);
        var done = await SeedEntryAsync(cid, CollectionEntryStatus.Done, doneAtUtc: doneAt);

        using var r1 = await SendAsync(Patch(_proUserId, EntryPath(cid, accepted), Body("accepted")));
        using var r2 = await SendAsync(Patch(_proUserId, EntryPath(cid, done), Body("done")));

        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal("accepted", (await JsonOf(r1)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        Assert.Equal("done", (await JsonOf(r2)).GetProperty("status").GetString());
        Assert.Empty(Envelopes());
        Assert.Equal(doneAt, (await ReadEntryAsync(done)).DoneAtUtc);
    }

    [Theory]
    [InlineData("{\"status\":\"received\"}")]
    [InlineData("{\"status\":\"Done\"}")]
    [InlineData("{\"status\":\"archived\"}")]
    [InlineData("{}")]
    public async Task InvalidTarget_Validation(string json)
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);

        using var response = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), json));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var err = await JsonOf(response);
        Assert.Equal("VALIDATION", err.GetProperty("code").GetString());
        Assert.Equal("status", err.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(CollectionEntryStatus.Received, (await ReadEntryAsync(eid)).Status);
        Assert.Empty(Envelopes());
    }

    [Fact]
    public async Task ForeignUnknownMalformedAndCrossCollection_AllNotFound()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var otherCid = await SeedCollectionAsync(_proUserId, "abcd2346");
        var foreignCid = await SeedCollectionAsync(_otherProUserId, "abcd2347");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);
        var foreignEid = await SeedEntryAsync(foreignCid, CollectionEntryStatus.Received);
        var crossEid = await SeedEntryAsync(otherCid, CollectionEntryStatus.Received);

        var paths = new[]
        {
            EntryPath(foreignCid, foreignEid),
            EntryPath(Guid.NewGuid(), eid),
            EntryPath(cid, Guid.NewGuid()),
            EntryPath(cid, crossEid),
            $"/api/v1/collections/xyz/entries/{eid:N}",
            $"/api/v1/collections/{cid:N}/entries/xyz"
        };
        foreach (var path in paths)
        {
            using var response = await SendAsync(Patch(_proUserId, path, Body("done")));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("NOT_FOUND", (await JsonOf(response)).GetProperty("code").GetString());
        }

        foreach (var id in new[] { eid, foreignEid, crossEid })
            Assert.Equal(CollectionEntryStatus.Received, (await ReadEntryAsync(id)).Status);
        Assert.Empty(Envelopes());
    }

    [Fact]
    public async Task NoCookie_Unauthenticated()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);

        using var response = await SendAsync(Patch(null, EntryPath(cid, eid), Body("done")));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task GateOff_FeatureDisabled()
    {
        await StartAsync(gateOn: false);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);

        using var response = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body("done")));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task BouncedAddress_DoneStands() // EC-029-2
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received, "bounced@x.com");
        _db.Set<EmailSuppression>().Add(new EmailSuppression { Id = Guid.NewGuid(), Address = "bounced@x.com", SenderEmail = null, CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        using var response = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body("done")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CollectionEntryStatus.Done, (await ReadEntryAsync(eid)).Status);
        Assert.Single(Envelopes());
    }

    [Fact]
    public async Task ConcurrentDoneAndAccept_SerialisedByRowLock() // two tabs
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);

        var responses = await Task.WhenAll(
            SendAndDisposeAsync(Patch(_proUserId, EntryPath(cid, eid), Body("done"))),
            SendAndDisposeAsync(Patch(_proUserId, EntryPath(cid, eid), Body("accepted"))));

        Assert.Contains(responses, s => s == HttpStatusCode.OK);
        Assert.All(responses, s => Assert.True(s is HttpStatusCode.OK or HttpStatusCode.BadRequest));

        // Invariant: publish order need not equal commit order, so rebuild the chain by following from -> to links starting at "received".
        var remaining = Envelopes();
        var current = "received";
        var followed = 0;
        while (remaining.FirstOrDefault(e => PayloadString(e, "from") == current) is { } next)
        {
            remaining.Remove(next);
            current = PayloadString(next, "to");
            followed++;
        }
        Assert.Empty(remaining); // the links cover every envelope
        Assert.Equal(current, EntryStatusRules_WireName((await ReadEntryAsync(eid)).Status)); // the chain ends at the stored status
        Assert.DoesNotContain(Envelopes(), env => PayloadString(env, "from") == "done"); // never leaves Done
        Assert.Equal(responses.Count(s => s == HttpStatusCode.OK), followed);
    }

    [Fact]
    public async Task FreeOwner_CanSetStatus() // D-23: no plan gate on writes
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_freeUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);

        using var response = await SendAsync(Patch(_freeUserId, EntryPath(cid, eid), Body("accepted")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CollectionEntryStatus.Accepted, (await ReadEntryAsync(eid)).Status);
    }

    [Fact]
    public async Task ClosedCollection_EntryStatusStillChanges() // US-028-03: closed is not deleted
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.Closed);
        var eid = await SeedEntryAsync(cid, CollectionEntryStatus.Received);

        using var response = await SendAsync(Patch(_proUserId, EntryPath(cid, eid), Body("accepted")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CollectionEntryStatus.Accepted, (await ReadEntryAsync(eid)).Status);
    }

    private async Task<HttpStatusCode> SendAndDisposeAsync(HttpRequestMessage request)
    {
        using var response = await SendAsync(request);
        return response.StatusCode;
    }

    private static string EntryStatusRules_WireName(byte status) => wa.domain.Collections.EntryStatusRules.WireName(status);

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
