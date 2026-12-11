using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.MsSql;
using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.domain;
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
        new(new CollectionDueStore(new WaDbContextFactory(_options)), _publisher, NullLogger<MarkCollectionsPastDueHandler>.Instance, TimeProvider.System);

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

        Assert.Equal(2, flipped);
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

        Assert.Equal(0, second);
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
        Assert.Equal(3, runs.Sum());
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

        Assert.Equal(1, next);
        Assert.Equal(CollectionStatus.PastDue, await StatusOfAsync(_c));
        Assert.Equal(3, _publisher.Published.Count);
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
