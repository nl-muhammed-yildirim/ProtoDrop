using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.MsSql;
using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Collections;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// F-COL-004 US-028-01: f-expire collection-due sub-step against a real SQL Server (Testcontainers).
/// The fake clock is the explicit nowUtc passed to RunAsync.
/// </summary>
public class CollectionDueTimerIntegrationTests : IAsyncLifetime
{
    // A fixed instant on a 15-min boundary.
    private static readonly DateTime T0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private MsSqlContainer _sql = null!;
    private DbContextOptions<WaDbContext> _options = null!;
    private WaDbContext _db = null!;
    private readonly RecordingPublisher _publisher = new();

    private Guid _a, _b, _c, _d, _e, _f;
    private Guid _ownerId;

    public async Task InitializeAsync()
    {
        _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _sql.StartAsync();
        _options = new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(_sql.GetConnectionString()).Options;
        _db = new WaDbContext(_options);
        await _db.Database.MigrateAsync();
        await SeedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
    }

    private MarkCollectionsPastDueHandler BuildTimer() =>
        new(new CollectionDueStore(new WaDbContextFactory(_options)), _publisher,
            new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, System.Text.Encoding.UTF8.GetBytes("test-key")),
            NullLogger<MarkCollectionsPastDueHandler>.Instance, TimeProvider.System);

    private async Task SeedAsync()
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == "free").Select(p => p.Id).FirstAsync();
        var owner = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = $"collector-{Guid.NewGuid():N}@example.com",
            DisplayName = "Collector",
            PlanId = planId,
            Theme = "system",
            CreatedAtUtc = T0.AddDays(-10)
        };
        _db.Set<AppUser>().Add(owner);
        _ownerId = owner.Id;

        Guid Add(string linkId, byte status, DateTime? due)
        {
            var c = new Collection
            {
                Id = Guid.NewGuid(),
                OwnerAppUserId = owner.Id,
                Title = "Client onboarding " + linkId,
                LinkId = linkId,
                Status = status,
                DueAtUtc = due,
                CreatedAtUtc = T0.AddDays(-10),
                RequireName = true,
                RequireEmail = false,
                RequireFiles = true
            };
            _db.Set<Collection>().Add(c);
            return c.Id;
        }

        _a = Add("aaaa2345", CollectionStatus.Open, T0.AddMinutes(-1));
        _b = Add("bbbb2345", CollectionStatus.Open, T0);
        _c = Add("cccc2345", CollectionStatus.Open, T0.AddMinutes(1));
        _d = Add("dddd2345", CollectionStatus.Open, null);
        _e = Add("eeee2345", CollectionStatus.PastDue, T0.AddDays(-1));
        _f = Add("ffff2345", CollectionStatus.Closed, T0.AddDays(-1));
        await _db.SaveChangesAsync();
    }

    private async Task<byte> StatusOfAsync(Guid id) =>
        await _db.Set<Collection>().AsNoTracking().Where(c => c.Id == id).Select(c => c.Status).SingleAsync();

    [Fact]
    public async Task Run_FlipsOnlyDueOpenCollections_OneEventEach() // AC-028-1, FR-028-5
    {
        var flipped = await BuildTimer().RunAsync(T0, CancellationToken.None);

        Assert.Equal(2, flipped.PastDue);
        Assert.Equal(0, flipped.Closed);
        Assert.Equal(CollectionStatus.PastDue, await StatusOfAsync(_a));
        Assert.Equal(CollectionStatus.PastDue, await StatusOfAsync(_b));
        Assert.Equal(CollectionStatus.Open, await StatusOfAsync(_c));
        Assert.Equal(CollectionStatus.Open, await StatusOfAsync(_d));
        Assert.Equal(CollectionStatus.PastDue, await StatusOfAsync(_e));
        Assert.Equal(CollectionStatus.Closed, await StatusOfAsync(_f));

        Assert.Equal(2, _publisher.Published.Count);
        Assert.All(_publisher.Published, e => Assert.Equal(EventType.CollectionStatusChanged, e.Type));
        Assert.All(_publisher.Published, e => Assert.Equal("pastDue", JsonOf(e).GetProperty("to").GetString()));
        Assert.Equal(
            new[] { _a, _b }.Select(i => i.ToString("n")).Order().ToArray(),
            _publisher.Published.Select(e => e.PartitionKey).Order().ToArray());
    }

    [Fact]
    public async Task Run_Twice_SameWindow_OneTransition() // AC-028-5
    {
        await BuildTimer().RunAsync(T0, CancellationToken.None);

        var second = await BuildTimer().RunAsync(T0.AddMinutes(5), CancellationToken.None); // second host, same 15-min window

        Assert.Equal(new CollectionDueCounts(0, 0), second);
        Assert.Equal(2, _publisher.Published.Count);
        Assert.Equal(1, await _db.Set<JobRun>().AsNoTracking().CountAsync(j => j.JobKey == "collection-due"));
    }

    [Fact]
    public async Task Run_TwoHostsConcurrently_EachDueCollectionFlippedOnce() // AC-028-5 row-level guard
    {
        // Different 15-min windows, so both hosts win their JobRun claim and scan the same due rows:
        // only the conditional UPDATE in TryMarkPastDueAsync decides who flips each collection.
        var runs = await Task.WhenAll(
            Task.Run(() => BuildTimer().RunAsync(T0.AddMinutes(1), CancellationToken.None)),
            Task.Run(() => BuildTimer().RunAsync(T0.AddMinutes(16), CancellationToken.None)));

        // At T0+1 min the collections a, b and c are all due for both hosts.
        Assert.Equal(3, runs.Sum(r => r.PastDue));
        Assert.Equal(CollectionStatus.PastDue, await StatusOfAsync(_a));
        Assert.Equal(CollectionStatus.PastDue, await StatusOfAsync(_b));
        Assert.Equal(CollectionStatus.PastDue, await StatusOfAsync(_c));
        Assert.Equal(CollectionStatus.Open, await StatusOfAsync(_d));
        Assert.Equal(3, _publisher.Published.Count(e => e.Type == EventType.CollectionStatusChanged));
        Assert.Equal(
            new[] { _a, _b, _c }.Select(i => i.ToString("n")).Order().ToArray(),
            _publisher.Published.Select(e => e.PartitionKey).Order().ToArray());
    }

    [Fact]
    public async Task Run_NextWindow_CatchesNewlyDue() // EC-028-2
    {
        await BuildTimer().RunAsync(T0, CancellationToken.None);
        Assert.Equal(CollectionStatus.Open, await StatusOfAsync(_c));

        var next = await BuildTimer().RunAsync(T0.AddMinutes(15), CancellationToken.None);

        Assert.Equal(1, next.PastDue);
        Assert.Equal(CollectionStatus.PastDue, await StatusOfAsync(_c));
        Assert.Equal(3, _publisher.Published.Count);
    }

    private async Task<Guid> AddCollectionAsync(string linkId, byte status, DateTime? due, DateTime? closedAt = null)
    {
        var c = new Collection
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = _ownerId,
            Title = "Client onboarding " + linkId,
            LinkId = linkId,
            Status = status,
            DueAtUtc = due,
            ClosedAtUtc = closedAt,
            CreatedAtUtc = T0.AddDays(-30),
            RequireName = true,
            RequireEmail = false,
            RequireFiles = true
        };
        _db.Set<Collection>().Add(c);
        await _db.SaveChangesAsync();
        return c.Id;
    }

    private async Task<(byte Status, DateTime? Due, DateTime? ClosedAt)> StateOfAsync(Guid id)
    {
        var c = await _db.Set<Collection>().AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Status, x.DueAtUtc, x.ClosedAtUtc }).SingleAsync();
        return (c.Status, c.DueAtUtc, c.ClosedAtUtc);
    }

    private List<EventEnvelope> EventsOf(Guid id)
    {
        lock (_publisher.Published) return _publisher.Published.Where(e => e.PartitionKey == id.ToString("n")).ToList();
    }

    private static string[] Wire(IEnumerable<EventEnvelope> events, string property) =>
        events.Select(e => JsonOf(e).GetProperty(property).GetString()!).ToArray();

    [Fact]
    public async Task Run_GraceEnded_ClosesAtBoundary_WithClosedAt() // AC-028-3
    {
        var atBoundary = await AddCollectionAsync("gggg2345", CollectionStatus.PastDue, T0 - CollectionLifecycle.DueGrace);
        var justBefore = await AddCollectionAsync("hhhh2345", CollectionStatus.PastDue, T0 - CollectionLifecycle.DueGrace + TimeSpan.FromMinutes(1));

        var counts = await BuildTimer().RunAsync(T0, CancellationToken.None);

        Assert.Equal(1, counts.Closed);
        var closed = await StateOfAsync(atBoundary);
        Assert.Equal(CollectionStatus.Closed, closed.Status);
        Assert.Equal(T0, closed.ClosedAt);
        var stillPastDue = await StateOfAsync(justBefore);
        Assert.Equal(CollectionStatus.PastDue, stillPastDue.Status);
        Assert.Null(stillPastDue.ClosedAt);
        var ev = Assert.Single(EventsOf(atBoundary));
        Assert.Equal("pastDue", JsonOf(ev).GetProperty("from").GetString());
        Assert.Equal("closed", JsonOf(ev).GetProperty("to").GetString());
        Assert.Equal("grace_ended", JsonOf(ev).GetProperty("reason").GetString());
        Assert.Empty(EventsOf(justBefore));
    }

    [Fact]
    public async Task Run_Twice_SameWindow_OneClose() // AC-028-5
    {
        var id = await AddCollectionAsync("gggg2345", CollectionStatus.PastDue, T0 - CollectionLifecycle.DueGrace);
        await BuildTimer().RunAsync(T0, CancellationToken.None);

        var second = await BuildTimer().RunAsync(T0.AddMinutes(5), CancellationToken.None);

        Assert.Equal(new CollectionDueCounts(0, 0), second);
        Assert.Single(EventsOf(id));
        Assert.Equal(1, await _db.Set<JobRun>().AsNoTracking().CountAsync(j => j.JobKey == "collection-due"));
    }

    [Fact]
    public async Task Run_TwoHostsConcurrently_ClosedOnce() // AC-028-5 row-level guard
    {
        var id = await AddCollectionAsync("gggg2345", CollectionStatus.PastDue, T0 - CollectionLifecycle.DueGrace - TimeSpan.FromHours(1));

        var runs = await Task.WhenAll(
            Task.Run(() => BuildTimer().RunAsync(T0.AddMinutes(1), CancellationToken.None)),
            Task.Run(() => BuildTimer().RunAsync(T0.AddMinutes(16), CancellationToken.None)));

        Assert.Equal(1, runs.Sum(r => r.Closed));
        Assert.Equal(CollectionStatus.Closed, (await StateOfAsync(id)).Status);
        Assert.Single(EventsOf(id));
    }

    [Fact]
    public async Task Run_AfterOutage_OpenGoesThroughPastDueToClosed() // EC-028-2
    {
        var id = await AddCollectionAsync("gggg2345", CollectionStatus.Open, T0.AddDays(-10));

        await BuildTimer().RunAsync(T0, CancellationToken.None);

        Assert.Equal(CollectionStatus.Closed, (await StateOfAsync(id)).Status);
        var events = EventsOf(id);
        Assert.Equal(["pastDue", "closed"], Wire(events, "to"));
    }

    [Fact]
    public async Task Reopen_WithoutDate_StaysOpenAcrossRuns() // T-028-01 edge case: a re-opened collection is not flipped back
    {
        var id = await AddCollectionAsync("gggg2345", CollectionStatus.Closed, T0.AddDays(-10), T0.AddDays(-3));
        var store = new CollectionStore(new WaDbContextFactory(_options));

        var change = await store.ReopenAsync(_ownerId, id, null, CancellationToken.None);
        await BuildTimer().RunAsync(T0, CancellationToken.None);
        await BuildTimer().RunAsync(T0.AddMinutes(15), CancellationToken.None);

        Assert.Equal(CollectionStatus.Closed, change!.From);
        var state = await StateOfAsync(id);
        Assert.Equal(CollectionStatus.Open, state.Status);
        Assert.Null(state.Due);
        Assert.Null(state.ClosedAt);
        Assert.Empty(EventsOf(id));
    }

    [Fact]
    public async Task Reopen_PastDueWithFutureDate_StaysOpen_ThenFollowsTheNewDate() // EC-028-4
    {
        var id = await AddCollectionAsync("gggg2345", CollectionStatus.PastDue, T0.AddDays(-2));
        var store = new CollectionStore(new WaDbContextFactory(_options));

        await store.ReopenAsync(_ownerId, id, T0.AddDays(1), CancellationToken.None);
        await BuildTimer().RunAsync(T0, CancellationToken.None);
        Assert.Equal(CollectionStatus.Open, (await StateOfAsync(id)).Status);

        await BuildTimer().RunAsync(T0.AddDays(1), CancellationToken.None);
        Assert.Equal(CollectionStatus.PastDue, (await StateOfAsync(id)).Status);
    }

    private static JsonElement JsonOf(EventEnvelope e) => JsonDocument.Parse(JsonSerializer.Serialize(e.Payload)).RootElement;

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
