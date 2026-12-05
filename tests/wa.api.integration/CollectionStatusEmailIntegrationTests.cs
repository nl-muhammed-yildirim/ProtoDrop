using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.MsSql;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Collections;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-029-02 (AC-029-1/3/4/5, EC-029-2): the contributor "submission complete" email through the real CollectionEmailStore, EmailStore and the real
/// collection-done / declined / accepted templates on SQL Server. No API host; the handler is composed like f-email does and fed the status-changed envelope.
/// </summary>
public class CollectionStatusEmailIntegrationTests : IAsyncLifetime
{
    private const string Contributor = "maria@example.com";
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
    public async Task Done_ContributorGetsOneCompleteEmail_ReplaySafe()
    {
        var seed = await SeedAsync(Contributor);
        var rig = new Rig(_options);
        var envelope = Envelope(seed);

        await rig.Handler().HandleAsync(envelope, 1, 5, CancellationToken.None);
        await rig.Handler().HandleAsync(envelope, 1, 5, CancellationToken.None);
        await rig.Handler().HandleAsync(Envelope(seed), 1, 5, CancellationToken.None); // new instance, new event id

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Equal(Contributor, sent.To);
        Assert.Equal("Your submission to Client onboarding is complete.", sent.Subject);
        Assert.Contains("/collect/abcd2345", sent.HtmlBody);
        Assert.Contains("Open Client onboarding", sent.HtmlBody);
        Assert.Contains("/unsubscribe/", sent.HtmlBody);
        Assert.DoesNotContain("{{", sent.HtmlBody);
        Assert.DoesNotContain("{{", sent.TextBody);
        Assert.DoesNotContain('!', sent.TextBody);
        Assert.DoesNotContain('!', sent.Subject);
        Assert.Equal(1, await MarkerCountAsync(DoneKey(seed)));
        Assert.Single(rig.Events.Published);
    }

    [Fact]
    public async Task Done_SuppressedForCollector_NoEmail()
    {
        var seed = await SeedAsync(Contributor);
        _db.Set<EmailSuppression>().Add(new EmailSuppression
        {
            Id = Guid.NewGuid(),
            Address = Contributor,
            SenderEmail = seed.OwnerEmail,
            CreatedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
        var rig = new Rig(_options);

        await rig.Handler().HandleAsync(Envelope(seed), 1, 5, CancellationToken.None);

        Assert.Empty(rig.Sender.Sent);
        Assert.Equal(0, await MarkerCountAsync(DoneKey(seed)));
    }

    [Fact]
    public async Task Done_NoContributorEmail_NothingAttempted()
    {
        var seed = await SeedAsync(null);
        var rig = new Rig(_options);

        await rig.Handler().HandleAsync(Envelope(seed), 1, 5, CancellationToken.None);

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Events.Published);
        Assert.Equal(0, await MarkerCountAsync(DoneKey(seed)));
    }

    [Fact]
    public async Task Done_FinalAttemptFails_EmailFailed_DoneStands()
    {
        var seed = await SeedAsync(Contributor);
        var rig = new Rig(_options) { Sender = { ThrowOnSend = new InvalidOperationException("outage") } };

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Handler().HandleAsync(Envelope(seed), 5, 5, CancellationToken.None));

        var failed = Assert.Single(rig.Events.Published);
        Assert.Equal(EventType.EmailFailed, failed.Type);
        var entry = await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync(e => e.Id == seed.EntryId);
        Assert.Equal(CollectionEntryStatus.Done, entry.Status);
        Assert.Equal(seed.DoneAtUtc, entry.DoneAtUtc);
        Assert.Equal(0, await MarkerCountAsync(DoneKey(seed)));
    }

    [Fact]
    public async Task Declined_ResubmitEmail_ReplaySafe_ThenReaccept_ThenDeclineAgain()
    {
        var seed = await SeedAsync(Contributor, CollectionEntryStatus.Declined);
        var rig = new Rig(_options);
        var envD1 = Envelope(seed, CollectionEntryStatus.Declined);

        await rig.Handler().HandleAsync(envD1, 1, 5, CancellationToken.None);
        await rig.Handler().HandleAsync(envD1, 1, 5, CancellationToken.None); // replay, new handler instance

        var first = Assert.Single(rig.Sender.Sent);
        Assert.Equal("Your submission to Client onboarding was declined — you can resubmit.", first.Subject);
        Assert.Contains("/collect/abcd2345?resubmit", first.HtmlBody);
        Assert.DoesNotContain("{{", first.HtmlBody);
        Assert.DoesNotContain("{{", first.TextBody);

        await SetStatusAsync(seed, CollectionEntryStatus.Accepted);
        await rig.Handler().HandleAsync(Envelope(seed, CollectionEntryStatus.Accepted), 1, 5, CancellationToken.None);
        Assert.Equal(2, rig.Sender.Sent.Count);
        Assert.Equal("Your submission to Client onboarding was accepted.", rig.Sender.Sent[1].Subject);
        Assert.DoesNotContain("/collect/", rig.Sender.Sent[1].HtmlBody);

        await SetStatusAsync(seed, CollectionEntryStatus.Declined);
        await rig.Handler().HandleAsync(Envelope(seed, CollectionEntryStatus.Declined), 1, 5, CancellationToken.None);
        Assert.Equal(3, rig.Sender.Sent.Count);

        Assert.Equal(1, await MarkerCountAsync(CollectionStatusEmails.NotifiedJobKey(seed.EntryId, CollectionEntryStatus.Declined, envD1.EventId)));
    }

    private Task SetStatusAsync(Seed seed, byte status) =>
        _db.Set<CollectionEntry>().Where(e => e.Id == seed.EntryId).ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, status));

    private sealed record Seed(Guid CollectionId, Guid EntryId, string OwnerEmail, DateTime? DoneAtUtc);

    private async Task<Seed> SeedAsync(string? contributorEmail, byte status = CollectionEntryStatus.Done)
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
            RequireName = true,
            RequireEmail = false,
            RequireFiles = true
        };
        var doneAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var entry = new CollectionEntry
        {
            Id = Guid.NewGuid(),
            CollectionId = collection.Id,
            SenderName = "Maria",
            SenderEmail = contributorEmail,
            FileCount = 1,
            SizeBytes = 10,
            Status = status,
            DoneAtUtc = status == CollectionEntryStatus.Done ? doneAt : null,
            CreatedAtUtc = doneAt.AddHours(-1)
        };
        _db.Set<AppUser>().Add(owner);
        _db.Set<Collection>().Add(collection);
        _db.Set<CollectionEntry>().Add(entry);
        await _db.SaveChangesAsync();
        return new Seed(collection.Id, entry.Id, owner.Email, entry.DoneAtUtc);
    }

    /// <summary>Builds the envelope like SetEntryStatusHandler and round-trips it through JSON as the f-email dispatcher does.</summary>
    private static EventEnvelope Envelope(Seed seed, byte to = CollectionEntryStatus.Done)
    {
        var built = new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.CollectionEntryStatusChanged,
            Version = 1,
            OccurredAtUtc = DateTime.UtcNow,
            CorrelationId = Guid.NewGuid(),
            PartitionKey = seed.EntryId.ToString("n"),
            Payload = new
            {
                collectionId = seed.CollectionId,
                entryId = seed.EntryId,
                from = EntryStatusRules.WireName(CollectionEntryStatus.Received),
                to = EntryStatusRules.WireName(to)
            }
        };
        return JsonSerializer.Deserialize<EventEnvelope>(JsonSerializer.Serialize(built))!;
    }

    private static string DoneKey(Seed seed) => CollectionStatusEmails.NotifiedJobKey(seed.EntryId, CollectionEntryStatus.Done, Guid.Empty);

    private async Task<int> MarkerCountAsync(string key)
    {
        return await _db.Set<JobRun>().AsNoTracking().CountAsync(j => j.JobKey == key);
    }

    private sealed class Rig(DbContextOptions<WaDbContext> options)
    {
        public CapturingEmailSender Sender { get; } = new();
        public RecordingPublisher Events { get; } = new();

        public SendCollectionStatusEmailHandler Handler()
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Wa:Url:Public"] = "http://localhost:5173",
                ["Wa:Email:FromAddress"] = "no-reply@protodrop.com",
                ["Wa:Jwt:Secret"] = Secret
            }).Build();
            var factory = new AppDbContextFactory(options);
            return new SendCollectionStatusEmailHandler(
                new CollectionEmailStore(factory),
                new EmailStore(factory),
                Sender,
                Events,
                config,
                new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, Encoding.UTF8.GetBytes("test-key")),
                NullLogger<SendCollectionStatusEmailHandler>.Instance,
                Path.Combine(AppContext.BaseDirectory, "Emails", "templates"),
                TimeProvider.System);
        }
    }

    private sealed class CapturingEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Exception? ThrowOnSend { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (ThrowOnSend is not null)
                throw ThrowOnSend;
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
