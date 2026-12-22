using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.MsSql;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.EmailSettings;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// CHORE-collector-new-submission-email (FR-029-5/7, TA-5.2, TA-6.7 #7): the collector "new submission" email through the real CollectionEmailStore, EmailStore,
/// EmailNotificationsStore and the real collection-new-submission templates on SQL Server. No API host; the handler is composed like f-email does.
/// </summary>
public class CollectionSubmissionEmailIntegrationTests : IAsyncLifetime
{
    private const string Secret = "integration-secret-0123456789abcdef0123456789abcdef";

    private MsSqlContainer _sql = null!;
    private DbContextOptions<WaDbContext> _options = null!;
    private WaDbContext _db = null!;

    public async Task InitializeAsync()
    {
        _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _sql.StartAsync();
        _options = new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(_sql.GetConnectionString()).Options;
        _db = new WaDbContext(_options);
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
    }

    [Fact]
    public async Task NamedEntry_OwnerGetsOneEmail_ReplaySafe()
    {
        var seed = await SeedAsync("Maria");
        var rig = new Rig(_options);
        var envelope = Envelope(seed);

        await rig.Handler().HandleAsync(envelope, 1, 5, CancellationToken.None);
        await rig.Handler().HandleAsync(envelope, 1, 5, CancellationToken.None);
        await rig.Handler().HandleAsync(Envelope(seed), 1, 5, CancellationToken.None); // new instance, new event id

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Equal(seed.OwnerEmail, sent.To);
        Assert.Equal("New submission to Client onboarding from Maria", sent.Subject);
        Assert.Contains($"/collections/{seed.CollectionId:n}", sent.HtmlBody);
        Assert.Contains("/unsubscribe/", sent.HtmlBody);
        Assert.DoesNotContain("{{", sent.HtmlBody);
        Assert.DoesNotContain("{{", sent.TextBody);
        Assert.DoesNotContain('!', sent.TextBody);
        Assert.DoesNotContain('!', sent.Subject);
        Assert.Equal(1, await MarkerCountAsync(seed));
        Assert.Single(rig.Events.Published);
    }

    [Fact]
    public async Task EntryWithoutName_UsesNoNameSubject()
    {
        var seed = await SeedAsync(null);
        var rig = new Rig(_options);

        await rig.Handler().HandleAsync(Envelope(seed), 1, 5, CancellationToken.None);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Equal("New submission to Client onboarding", sent.Subject);
        Assert.DoesNotContain(" from ", sent.HtmlBody);
        Assert.DoesNotContain("{{", sent.HtmlBody);
    }

    [Fact]
    public async Task SuppressedOwnerAddress_NoEmail_NoMarker()
    {
        var seed = await SeedAsync("Maria");
        _db.Set<EmailSuppression>().Add(new EmailSuppression
        {
            Id = Guid.NewGuid(),
            Address = seed.OwnerEmail,
            SenderEmail = seed.OwnerEmail,
            CreatedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
        var rig = new Rig(_options);

        await rig.Handler().HandleAsync(Envelope(seed), 1, 5, CancellationToken.None);

        Assert.Empty(rig.Sender.Sent);
        Assert.Equal(0, await MarkerCountAsync(seed));
    }

    [Fact]
    public async Task OwnerMutedNotifications_NoEmail()
    {
        var seed = await SeedAsync("Maria");
        await _db.Set<AppUser>().Where(u => u.Id == seed.OwnerId).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailNotificationsEnabled, false));
        var rig = new Rig(_options);

        await rig.Handler().HandleAsync(Envelope(seed), 1, 5, CancellationToken.None);

        Assert.Empty(rig.Sender.Sent);
        Assert.Equal(0, await MarkerCountAsync(seed));
    }

    private sealed record Seed(Guid CollectionId, Guid EntryId, Guid OwnerId, string OwnerEmail);

    private async Task<Seed> SeedAsync(string? name)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == "free").Select(p => p.Id).FirstAsync();
        var owner = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = $"collector-{Guid.NewGuid():N}@example.com",
            DisplayName = "Collector",
            PlanId = planId,
            Theme = "system",
            CreatedAtUtc = DateTime.UtcNow
        };
        var collection = new Collection
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = owner.Id,
            Title = "Client onboarding",
            LinkId = "abcd2345",
            Status = CollectionStatus.Open,
            CreatedAtUtc = DateTime.UtcNow,
            RequireName = false,
            RequireEmail = false,
            RequireFiles = true
        };
        var entry = new CollectionEntry
        {
            Id = Guid.NewGuid(),
            CollectionId = collection.Id,
            SenderName = name,
            SenderEmail = null,
            FileCount = 1,
            SizeBytes = 10,
            Status = CollectionEntryStatus.Received,
            CreatedAtUtc = DateTime.UtcNow
        };
        _db.Set<AppUser>().Add(owner);
        _db.Set<Collection>().Add(collection);
        _db.Set<CollectionEntry>().Add(entry);
        await _db.SaveChangesAsync();
        return new Seed(collection.Id, entry.Id, owner.Id, owner.Email);
    }

    /// <summary>Builds the envelope like FinalizeSubmissionHandler and round-trips it through JSON as the f-email dispatcher does.</summary>
    private static EventEnvelope Envelope(Seed seed)
    {
        var built = new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.CollectionEntryCreated,
            Version = 1,
            OccurredAtUtc = DateTime.UtcNow,
            CorrelationId = Guid.NewGuid(),
            PartitionKey = seed.EntryId.ToString("n"),
            Payload = new { collectionId = seed.CollectionId, entryId = seed.EntryId, senderEmail = (string?)null, sizeBytes = 10L, fileCount = 1 }
        };
        return JsonSerializer.Deserialize<EventEnvelope>(JsonSerializer.Serialize(built))!;
    }

    private async Task<int> MarkerCountAsync(Seed seed)
    {
        var key = SendCollectionSubmissionEmailHandler.NotifiedJobKey(seed.EntryId);
        return await _db.Set<JobRun>().AsNoTracking().CountAsync(j => j.JobKey == key);
    }

    private sealed class Rig(DbContextOptions<WaDbContext> options)
    {
        public CapturingEmailSender Sender { get; } = new();
        public RecordingPublisher Events { get; } = new();

        public SendCollectionSubmissionEmailHandler Handler()
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Wa:Url:Public"] = "http://localhost:5173",
                ["Wa:Email:FromAddress"] = "no-reply@protodrop.com",
                ["Wa:Jwt:Secret"] = Secret
            }).Build();
            var factory = new AppDbContextFactory(options);
            var gate = new OwnerNotificationGate(new EmailNotificationsStore(factory), new AlwaysTrueFlags(), NullLogger<OwnerNotificationGate>.Instance);
            return new SendCollectionSubmissionEmailHandler(
                new CollectionEmailStore(factory),
                new EmailStore(factory),
                gate,
                Sender,
                Events,
                config,
                new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, Encoding.UTF8.GetBytes("test-key")),
                NullLogger<SendCollectionSubmissionEmailHandler>.Instance,
                Path.Combine(AppContext.BaseDirectory, "Emails", "templates"),
                TimeProvider.System);
        }
    }

    private sealed class AlwaysTrueFlags : IFlagResolver
    {
        public Task<T> ResolveFlag<T>(string key, T defaultValue, CancellationToken cancellationToken = default) => Task.FromResult((T)(object)true);
    }

    private sealed class CapturingEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
