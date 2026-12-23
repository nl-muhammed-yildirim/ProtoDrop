using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.MsSql;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-035-01 (AC-035-1, AC-035-4, TA-5.2): the album invite email through the real stores and templates on SQL Server. No API host; the handler is composed like f-email does.
/// </summary>
public class AlbumInviteEmailIntegrationTests : IAsyncLifetime
{
    private const string Secret = "integration-secret-0123456789abcdef0123456789abcdef";

    private SharedMsSql _sql = null!;
    private DbContextOptions<WaDbContext> _options = null!;
    private WaDbContext _db = null!;
    private readonly CapturingEmailSender _sender = new();

    public async Task InitializeAsync()
    {
        _sql = new SharedMsSql();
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
    public async Task AC035_1_AC035_3_TwoInvites_BothSent_WorkingLink_StatesNoExpiry_RedeliveryNoop()
    {
        var albumId = await SeedAsync();
        var envelope = Envelope(albumId, "ana@example.com", "bo@example.com");

        await Handler().HandleAsync(envelope, 1, 5, CancellationToken.None);
        await Handler().HandleAsync(envelope, 1, 5, CancellationToken.None);

        Assert.Equal(["ana@example.com", "bo@example.com"], _sender.Sent.Select(m => m.To));
        Assert.All(_sender.Sent, m =>
        {
            Assert.Equal("You're invited to Summer", m.Subject);
            Assert.Contains("/album/abcd2345", m.HtmlBody);
            Assert.Contains("/album/abcd2345", m.TextBody);
            Assert.DoesNotContain("{{", m.HtmlBody);
            Assert.DoesNotContain("{{", m.TextBody);
            Assert.Contains("This link doesn't expire.", m.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("This link doesn't expire.", m.TextBody, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AC035_4_SuppressedForThisOwner_NotSent_OtherOwnerUnaffected()
    {
        var albumId = await SeedAsync();
        _db.Set<EmailSuppression>().Add(new EmailSuppression { Id = Guid.NewGuid(), CreatedAtUtc = DateTime.UtcNow, Address = "bo@example.com", SenderEmail = "album-owner@example.com" });
        _db.Set<EmailSuppression>().Add(new EmailSuppression { Id = Guid.NewGuid(), CreatedAtUtc = DateTime.UtcNow, Address = "cy@example.com", SenderEmail = "someone-else@example.com" });
        await _db.SaveChangesAsync();

        await Handler().HandleAsync(Envelope(albumId, "bo@example.com", "cy@example.com", "ana@example.com"), 1, 5, CancellationToken.None);

        Assert.Equal(["cy@example.com", "ana@example.com"], _sender.Sent.Select(m => m.To));
    }

    private async Task<Guid> SeedAsync()
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        var owner = new AppUser { Id = Guid.NewGuid(), Email = "album-owner@example.com", DisplayName = "Ana", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow };
        var album = new Album { Id = Guid.NewGuid(), OwnerAppUserId = owner.Id, Title = "Summer", LinkId = "abcd2345", CreatedAtUtc = DateTime.UtcNow };
        _db.Set<AppUser>().Add(owner);
        _db.Set<Album>().Add(album);
        await _db.SaveChangesAsync();
        return album.Id;
    }

    /// <summary>Builds the envelope like InviteToAlbumHandler and round-trips it through JSON as the f-email dispatcher does.</summary>
    private static EventEnvelope Envelope(Guid albumId, params string[] emails) =>
        JsonSerializer.Deserialize<EventEnvelope>(JsonSerializer.Serialize(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.AlbumInvited,
            Version = 1,
            OccurredAtUtc = DateTime.UtcNow,
            CorrelationId = Guid.NewGuid(),
            PartitionKey = albumId.ToString("n"),
            Payload = new { albumId, emails }
        }))!;

    private SendAlbumShareEmailHandler Handler()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Wa:Url:Public"] = "http://localhost:5173",
            ["Wa:Email:FromAddress"] = "no-reply@protodrop.com",
            ["Wa:Jwt:Secret"] = Secret
        }).Build();
        var factory = new AppDbContextFactory(_options);
        return new SendAlbumShareEmailHandler(
            new AlbumShareEmailStore(factory),
            new CollectionEmailStore(factory),
            new EmailStore(factory),
            _sender,
            new NullPublisher(),
            config,
            new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, Encoding.UTF8.GetBytes("test-key")),
            NullLogger<SendAlbumShareEmailHandler>.Instance,
            Path.Combine(AppContext.BaseDirectory, "Emails", "templates"),
            TimeProvider.System);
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

    private sealed class NullPublisher : IEventPublisher
    {
        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken) =>
            Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
    }
}
