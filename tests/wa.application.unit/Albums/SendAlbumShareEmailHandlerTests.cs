using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-035-01 (AC-035-1, AC-035-4, TA-5.2, TA-9.4): the album invite email.</summary>
public sealed class SendAlbumShareEmailHandlerTests : IDisposable
{
    private const string Owner = "ana@example.com";
    private static readonly Guid OwnerId = Guid.NewGuid();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wa-album-share-tpl-" + Guid.NewGuid().ToString("n"));
    private readonly AlbumWorld _w = new();
    private readonly ShareStore _store = new();
    private readonly Markers _markers = new();
    private readonly Suppressions _suppressions = new();
    private readonly Mail _mail = new();
    private readonly BrandingStore _branding = new();
    private string? _secret = System.Text.Encoding.UTF8.GetString(AlbumWorld.Key);

    public SendAlbumShareEmailHandlerTests()
    {
        var dir = Path.Combine(_root, SendAlbumShareEmailHandler.Folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "en.html"), "<p>{{AlbumTitle}} from {{OwnerName}}</p><a href=\"{{CtaUrl}}\">Open</a><a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>");
        File.WriteAllText(Path.Combine(dir, "en.txt"), "{{AlbumTitle}} From {{OwnerName}} {{CtaUrl}} {{UnsubscribeUrl}}");
        _store.Context = new("Summer", "abcd2345", Owner, "Ana", OwnerId);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private Task Handle(object? payload = null, EventEnvelope? same = null, int attempt = 1, string[]? emails = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Wa:Url:Public"] = "https://protodrop.com",
            ["Wa:Jwt:Secret"] = _secret
        }).Build();
        var handler = new SendAlbumShareEmailHandler(
            _store, _markers, _suppressions, _mail, _w.Events, config, new WaTelemetryReporter(new CapturingLogger<WaTelemetryReporter>(), [1, 2, 3]),
            NullLogger<SendAlbumShareEmailHandler>.Instance, _branding, new Features(), _root, _w.Time);
        return handler.HandleAsync(same ?? Envelope(payload ?? new { albumId = _w.Album.Id, emails = emails ?? ["maria@example.com", "bo@example.com"] }), attempt, 5, CancellationToken.None);
    }

    private EventEnvelope Envelope(object payload) => new()
    {
        EventId = Guid.NewGuid(),
        Type = EventType.AlbumInvited,
        Version = 1,
        OccurredAtUtc = AlbumWorld.Now.UtcDateTime,
        CorrelationId = Guid.NewGuid(),
        PartitionKey = _w.Album.Id.ToString("n"),
        Payload = payload
    };

    [Fact]
    public async Task TwoAddresses_TwoEmails_LinkSubjectFrom()
    {
        await Handle();

        Assert.Equal(2, _mail.Sent.Count);
        Assert.All(_mail.Sent, m =>
        {
            Assert.Equal("You're invited to Summer", m.Subject);
            Assert.Contains("https://protodrop.com/album/abcd2345", m.TextBody, StringComparison.Ordinal);
            Assert.Contains("From Ana", m.TextBody, StringComparison.Ordinal);
            Assert.Contains("/unsubscribe/", m.TextBody, StringComparison.Ordinal);
            Assert.DoesNotContain("{{", m.TextBody, StringComparison.Ordinal);
            Assert.DoesNotContain("{{", m.HtmlBody, StringComparison.Ordinal);
        });
        Assert.Equal(["maria@example.com", "bo@example.com"], _mail.Sent.Select(m => m.To));
    }

    [Fact]
    public async Task OwnersOwnAddress_IsSent()
    {
        await Handle(emails: [Owner]);

        Assert.Equal(Owner, Assert.Single(_mail.Sent).To);
    }

    [Fact]
    public async Task Suppressed_Skipped_KeyIsOwnerEmail()
    {
        _suppressions.Suppressed.Add("bo@example.com");

        await Handle();

        Assert.Equal("maria@example.com", Assert.Single(_mail.Sent).To);
        Assert.Equal(Owner, _suppressions.SenderEmail);
    }

    [Fact]
    public async Task Redelivery_SendsNothingMore()
    {
        var envelope = Envelope(new { albumId = _w.Album.Id, emails = new[] { "maria@example.com", "bo@example.com" } });

        await Handle(same: envelope);
        await Handle(same: envelope);

        Assert.Equal(2, _mail.Sent.Count);
    }

    [Fact]
    public async Task OneFails_OthersStillSent_ThenThrows()
    {
        _mail.FailFor = "maria@example.com";

        await Assert.ThrowsAsync<IOException>(() => Handle());

        Assert.Equal("bo@example.com", Assert.Single(_mail.Sent).To);
        Assert.Single(_markers.Marked); // only the sent address has a marker
        Assert.EndsWith(":1", _markers.Marked.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FinalAttempt_PublishesEmailFailed()
    {
        _mail.FailFor = "maria@example.com";

        await Assert.ThrowsAsync<IOException>(() => Handle(attempt: 5));

        Assert.Contains(_w.Events.Published, e => e.Type == EventType.EmailFailed && System.Text.Json.JsonSerializer.Serialize(e.Payload).Contains("\"kind\":\"album_invite\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BlankDisplayName_FallsBackToLocalPart()
    {
        _store.Context = _store.Context! with { OwnerDisplayName = "  " };

        await Handle();

        Assert.Contains("From ana", _mail.Sent[0].TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TitleCannotInjectPlaceholder()
    {
        _store.Context = _store.Context! with { AlbumTitle = "{{OwnerName}}<b>" };

        await Handle();

        Assert.Contains("{{OwnerName}}&lt;b&gt;", _mail.Sent[0].HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task US035_03_AC1_ProOwnerWithOrg_FromLineShowsOrg_SubjectUnchanged()
    {
        _branding.Row = new("pro", "Studio Nova", null);

        await Handle();

        Assert.Equal(2, _mail.Sent.Count);
        Assert.All(_mail.Sent, m =>
        {
            Assert.Contains("From Studio Nova \u2014 Ana", m.TextBody, StringComparison.Ordinal);
            Assert.Contains("Studio Nova", m.HtmlBody, StringComparison.Ordinal);
            Assert.Equal("You're invited to Summer", m.Subject);
            Assert.Contains("https://protodrop.com/album/abcd2345", m.TextBody, StringComparison.Ordinal);
        });
        Assert.Equal(OwnerId, _branding.Asked);
    }

    [Fact]
    public async Task US035_03_AC2_ProOwnerWithoutOrg_PersonalNameOnly()
    {
        _branding.Row = new("pro", null, null);

        await Handle();

        Assert.All(_mail.Sent, m =>
        {
            Assert.Contains("From Ana", m.TextBody, StringComparison.Ordinal);
            Assert.DoesNotContain("\u2014", m.TextBody, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task FreeOwnerWithOrg_PlatformDefaultLine()
    {
        _branding.Row = new("free", "Studio Nova", null);

        await Handle();

        Assert.All(_mail.Sent, m =>
        {
            Assert.DoesNotContain("Studio Nova", m.TextBody, StringComparison.Ordinal);
            Assert.DoesNotContain("Studio Nova", m.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("From Ana", m.TextBody, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ProOwnerLogoOnly_NoOrgInLine()
    {
        _branding.Row = new("pro", null, "logos/x.png");

        await Handle();

        Assert.All(_mail.Sent, m =>
        {
            Assert.Contains("From Ana", m.TextBody, StringComparison.Ordinal);
            Assert.DoesNotContain("\u2014", m.TextBody, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ProOwnerWithOrg_BlankDisplayName_OrgAndLocalPart()
    {
        _store.Context = _store.Context! with { OwnerDisplayName = "  " };
        _branding.Row = new("pro", "Studio Nova", null);

        await Handle();

        Assert.Contains("From Studio Nova \u2014 ana", _mail.Sent[0].TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrgNameCannotInjectPlaceholder_AndIsEncoded()
    {
        _branding.Row = new("pro", "{{AlbumTitle}}<b>", null);

        await Handle();

        Assert.Contains("{{AlbumTitle}}&lt;b&gt;", _mail.Sent[0].HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", _mail.Sent[0].HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrandingChangedBetweenInvites_LaterInviteUsesNew()
    {
        _branding.Row = new("pro", "Old Co", null);
        await Handle();
        _branding.Row = new("pro", "New Co", null);
        await Handle();

        Assert.Equal(4, _mail.Sent.Count);
        Assert.All(_mail.Sent.Take(2), m => Assert.Contains("Old Co", m.TextBody, StringComparison.Ordinal));
        Assert.All(_mail.Sent.Skip(2), m =>
        {
            Assert.Contains("New Co", m.TextBody, StringComparison.Ordinal);
            Assert.DoesNotContain("Old Co", m.TextBody, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task MissingAlbum_OrBadPayload_SendsNothing()
    {
        _store.Context = null;
        await Handle();

        _store.Context = new("Summer", "abcd2345", Owner, "Ana", OwnerId);
        await Handle(new { albumId = _w.Album.Id });
        await Handle(new { albumId = _w.Album.Id, emails = Array.Empty<string>() });

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task NoSecret_Throws()
    {
        _secret = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handle());
    }

    private sealed class BrandingStore : ISenderBrandingStore
    {
        public SenderBrandingRow? Row { get; set; }
        public Guid? Asked { get; private set; }

        public Task<SenderBrandingRow?> GetAsync(Guid ownerAppUserId, CancellationToken ct)
        {
            Asked = ownerAppUserId;
            return Task.FromResult(Row);
        }
    }

    private sealed class Features : IFeaturesProvider
    {
        public Task<PlanFeatures> Resolve(string? planCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanFeatures { Branding = planCode is "pro" or "business" });
    }

    private sealed class ShareStore : IAlbumShareEmailStore
    {
        public AlbumShareEmailContext? Context { get; set; }
        public Task<AlbumShareEmailContext?> GetAsync(Guid albumId, CancellationToken ct) => Task.FromResult(Context);
    }

    private sealed class Markers : ICollectionEmailStore
    {
        public HashSet<string> Marked { get; } = [];
        public Task<bool> WasNotifiedAsync(string markerKey, CancellationToken ct) => Task.FromResult(Marked.Contains(markerKey));

        public Task MarkNotifiedAsync(string markerKey, DateTime nowUtc, CancellationToken ct)
        {
            Marked.Add(markerKey);
            return Task.CompletedTask;
        }

        public Task<CollectionEntryEmailContext?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct) => throw new NotSupportedException();
        public Task<CollectionSubmissionEmailContext?> GetSubmissionAsync(Guid collectionId, Guid entryId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Suppressions : IEmailStore
    {
        public HashSet<string> Suppressed { get; } = [];
        public string? SenderEmail { get; private set; }

        public Task<IReadOnlySet<string>> GetSuppressedAddressesAsync(IReadOnlyCollection<string> addresses, string? senderEmail, CancellationToken ct)
        {
            SenderEmail = senderEmail;
            return Task.FromResult<IReadOnlySet<string>>(addresses.Where(Suppressed.Contains).ToHashSet());
        }

        public Task<EmailTransferContext?> GetTransferWithFilesAsync(Guid transferId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<EmailRecipient>> GetRecipientsAsync(Guid transferId, CancellationToken ct) => throw new NotSupportedException();
        public Task MarkNotifiedAsync(IReadOnlyCollection<Guid> recipientIds, DateTime notifiedAtUtc, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Mail : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public string? FailFor { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (message.To == FailFor) throw new IOException("send failed");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
