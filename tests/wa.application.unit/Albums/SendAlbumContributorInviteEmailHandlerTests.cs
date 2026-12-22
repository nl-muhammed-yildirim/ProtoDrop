using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-036-01 (TA-5.2, TA-9.4): the contributor invite email.</summary>
public sealed class SendAlbumContributorInviteEmailHandlerTests : IDisposable
{
    private const string Owner = "owner@example.com";
    private const string To = "maria@example.com";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wa-album-tpl-" + Guid.NewGuid().ToString("n"));
    private readonly AlbumWorld _w = new();
    private readonly InviteStore _store = new();
    private readonly Markers _markers = new();
    private readonly Suppressions _suppressions = new();
    private readonly Mail _mail = new();
    private string? _secret = System.Text.Encoding.UTF8.GetString(AlbumWorld.Key);

    public SendAlbumContributorInviteEmailHandlerTests()
    {
        var dir = Path.Combine(_root, SendAlbumContributorInviteEmailHandler.Folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "en.html"), "<p>{{AlbumTitle}} until {{ExpiresOn}}</p><a href=\"{{CtaUrl}}\">Add</a><a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>");
        File.WriteAllText(Path.Combine(dir, "en.txt"), "{{AlbumTitle}} until {{ExpiresOn}} {{CtaUrl}} {{UnsubscribeUrl}}");
        _store.Context = Context();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static AlbumInviteEmailContext Context(string title = "Summer") =>
        new(title, "abcd2345", Owner, AlbumStatus.Active, AlbumWorld.Now.UtcDateTime.AddDays(30), false);

    private Task Handle(int attempt = 1)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Wa:Url:Public"] = "https://protodrop.com",
            ["Wa:Jwt:Secret"] = _secret
        }).Build();
        var handler = new SendAlbumContributorInviteEmailHandler(
            _store, _markers, _suppressions, _mail, _w.Events, config, new WaTelemetryReporter(new CapturingLogger<WaTelemetryReporter>(), [1, 2, 3]),
            NullLogger<SendAlbumContributorInviteEmailHandler>.Instance, _root, _w.Time);
        return handler.HandleAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.AlbumContributorInvited,
            Version = 1,
            OccurredAtUtc = AlbumWorld.Now.UtcDateTime,
            CorrelationId = Guid.NewGuid(),
            PartitionKey = _w.Row.Id.ToString("n"),
            Payload = new { albumId = _w.Album.Id, contributorTokenId = _w.Row.Id, to = To }
        }, attempt, 3, CancellationToken.None);
    }

    [Fact]
    public async Task Sends_LinkTitleExpiry_AndReportsSent()
    {
        _store.Context = Context("A <b> party");

        await Handle();

        var mail = Assert.Single(_mail.Sent);
        Assert.Equal(To, mail.To);
        Assert.Contains($"https://protodrop.com/album/abcd2345/contribute/{_w.Link}", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("21 January 2027", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("A &lt;b&gt; party", mail.HtmlBody, StringComparison.Ordinal);
        Assert.Equal(EventType.EmailSent, Assert.Single(_w.Events.Published).Type);
    }

    [Fact]
    public async Task SecondDelivery_SendsNothing()
    {
        await Handle();
        await Handle();

        Assert.Single(_mail.Sent);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("expired")]
    [InlineData("closed")]
    [InlineData("gone")]
    [InlineData("suppressed")]
    public async Task UnusableLink_OrSuppressed_SendsNothing(string why)
    {
        _store.Context = why switch
        {
            "revoked" => Context() with { Revoked = true },
            "expired" => Context() with { ExpiresAtUtc = AlbumWorld.Now.UtcDateTime },
            "closed" => Context() with { Status = AlbumStatus.Closed },
            "gone" => null,
            _ => Context()
        };
        _suppressions.Suppress = why == "suppressed";

        await Handle();

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task MissingSecret_Throws()
    {
        _secret = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handle());
    }

    [Fact]
    public async Task FinalAttemptFails_EmailFailedPublished()
    {
        _mail.Throw = true;

        await Assert.ThrowsAsync<IOException>(() => Handle(attempt: 3));

        Assert.Equal(EventType.EmailFailed, Assert.Single(_w.Events.Published).Type);
        Assert.Empty(_markers.Marked);
    }

    private sealed class InviteStore : IAlbumInviteEmailStore
    {
        public AlbumInviteEmailContext? Context { get; set; }
        public Task<AlbumInviteEmailContext?> GetAsync(Guid tokenId, CancellationToken ct) => Task.FromResult(Context);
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
        public bool Suppress { get; set; }

        public Task<IReadOnlySet<string>> GetSuppressedAddressesAsync(IReadOnlyCollection<string> addresses, string? senderEmail, CancellationToken ct) =>
            Task.FromResult<IReadOnlySet<string>>(Suppress ? new HashSet<string>(addresses) : new HashSet<string>());

        public Task<EmailTransferContext?> GetTransferWithFilesAsync(Guid transferId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<EmailRecipient>> GetRecipientsAsync(Guid transferId, CancellationToken ct) => throw new NotSupportedException();
        public Task MarkNotifiedAsync(IReadOnlyCollection<Guid> recipientIds, DateTime notifiedAtUtc, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Mail : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public bool Throw { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (Throw) throw new IOException("send failed");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
