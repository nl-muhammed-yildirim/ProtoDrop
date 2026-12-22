using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
/// US-036-01 (TA-5.2): the contributor invite email through the real stores and templates on SQL Server. No API host; the handler is composed like f-email does.
/// </summary>
public class AlbumContributorInviteEmailIntegrationTests : IAsyncLifetime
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
    public async Task OneEmail_LinkTokenIsAccepted_SecondDeliverySendsNothing()
    {
        var (albumId, tokenId) = await SeedAsync(revoked: false);
        var envelope = Envelope(albumId, tokenId);

        await Handler().HandleAsync(envelope, 1, 5, CancellationToken.None);
        await Handler().HandleAsync(envelope, 1, 5, CancellationToken.None);

        var sent = Assert.Single(_sender.Sent);
        Assert.Equal("maria@example.com", sent.To);
        Assert.Equal("You are invited to add files to Summer", sent.Subject);
        Assert.DoesNotContain("{{", sent.HtmlBody);
        Assert.DoesNotContain("{{", sent.TextBody);
        var token = Regex.Match(sent.TextBody, "/album/abcd2345/contribute/([A-Za-z0-9_-]{64})").Groups[1].Value;
        Assert.Equal(tokenId, new ContributorLinkTokens(Encoding.UTF8.GetBytes(Secret)).Read(token));
    }

    [Fact]
    public async Task RevokedLink_NoEmail()
    {
        var (albumId, tokenId) = await SeedAsync(revoked: true);

        await Handler().HandleAsync(Envelope(albumId, tokenId), 1, 5, CancellationToken.None);

        Assert.Empty(_sender.Sent);
    }

    private async Task<(Guid AlbumId, Guid TokenId)> SeedAsync(bool revoked)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        var owner = new AppUser { Id = Guid.NewGuid(), Email = "album-owner@example.com", DisplayName = "Ana", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow };
        var album = new Album { Id = Guid.NewGuid(), OwnerAppUserId = owner.Id, Title = "Summer", LinkId = "abcd2345", CreatedAtUtc = DateTime.UtcNow };
        var token = new ContributorToken
        {
            Id = Guid.NewGuid(),
            AlbumId = album.Id,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(30),
            RevokedAtUtc = revoked ? DateTime.UtcNow : null
        };
        _db.Set<AppUser>().Add(owner);
        _db.Set<Album>().Add(album);
        _db.Set<ContributorToken>().Add(token);
        await _db.SaveChangesAsync();
        return (album.Id, token.Id);
    }

    /// <summary>Builds the envelope like InviteAlbumContributorHandler and round-trips it through JSON as the f-email dispatcher does.</summary>
    private static EventEnvelope Envelope(Guid albumId, Guid tokenId) =>
        JsonSerializer.Deserialize<EventEnvelope>(JsonSerializer.Serialize(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.AlbumContributorInvited,
            Version = 1,
            OccurredAtUtc = DateTime.UtcNow,
            CorrelationId = Guid.NewGuid(),
            PartitionKey = tokenId.ToString("n"),
            Payload = new { albumId, contributorTokenId = tokenId, to = "maria@example.com" }
        }))!;

    private SendAlbumContributorInviteEmailHandler Handler()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Wa:Url:Public"] = "http://localhost:5173",
            ["Wa:Email:FromAddress"] = "no-reply@protodrop.com",
            ["Wa:Jwt:Secret"] = Secret
        }).Build();
        var factory = new AppDbContextFactory(_options);
        return new SendAlbumContributorInviteEmailHandler(
            new AlbumInviteEmailStore(factory),
            new CollectionEmailStore(factory),
            new EmailStore(factory),
            _sender,
            new NullPublisher(),
            config,
            new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, Encoding.UTF8.GetBytes("test-key")),
            NullLogger<SendAlbumContributorInviteEmailHandler>.Instance,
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
