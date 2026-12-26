using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.unit.Albums;
using wa.application.unit.EmailSettings;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Documents;
using wa.application.UseCases.EmailSettings;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-033-02 (AC-033-2, D-40, TA-5.2, TA-6.7 #7, TA-9.4): the final_ready email goes once to the sender and to each signer, with a personal link.</summary>
public sealed class SendDocumentFinalEmailHandlerTests : IDisposable
{
    private const string Owner = "ana@example.com";
    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid DocumentId = Guid.NewGuid();
    private static readonly Guid Signer1 = Guid.NewGuid();
    private static readonly Guid Signer2 = Guid.NewGuid();
    private static readonly DateTime At1 = new(2026, 12, 20, 9, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime At2 = new(2026, 12, 21, 14, 5, 0, DateTimeKind.Utc);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wa-doc-final-tpl-" + Guid.NewGuid().ToString("n"));
    private readonly SignerLinkTokens _tokens = new(AlbumWorld.Key);
    private readonly AlbumEvents _events = new();
    private readonly Store _store = new();
    private readonly Markers _markers = new();
    private readonly Suppressions _suppressions = new();
    private readonly Mail _mail = new();
    private readonly StubEmailNotificationsStore _notifications = new();
    private readonly StubFlagResolver _flags = new();
    private string? _secret = System.Text.Encoding.UTF8.GetString(AlbumWorld.Key);

    public SendDocumentFinalEmailHandlerTests()
    {
        var dir = Path.Combine(_root, SendDocumentFinalEmailHandler.Folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "en.html"), "<h1>{{DocumentTitle}}</h1><ul>{{SignerList}}</ul><a href=\"{{CtaUrl}}\">Download</a><a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>");
        File.WriteAllText(Path.Combine(dir, "en.txt"), "{{DocumentTitle}}\nSigned by:\n{{SignerList}}{{CtaUrl}} {{UnsubscribeUrl}}");
        _store.Context = Context(DocumentStatus.Completed);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static DocumentRecipient R(Guid id, int order, string address, DateTime? at) =>
        new() { Id = id, DocumentId = DocumentId, Order = order, Address = address, Status = DocumentRecipientStatus.Signed, SignedAtUtc = at };

    private static DocumentSignerEmailContext Context(byte status, string title = "NDA", string ownerEmail = Owner, string firstSigner = "maria@example.com") => new(
        title, "abcd2345", status, ownerEmail, "Ana", OwnerId,
        [R(Signer1, 1, firstSigner, At1), R(Signer2, 2, "joao@example.com", At2)]);

    private Task Handle(EventEnvelope? same = null, int attempt = 1)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Wa:Url:Public"] = "https://protodrop.com",
            ["Wa:Jwt:Secret"] = _secret
        }).Build();
        var gate = new OwnerNotificationGate(_notifications, _flags, NullLogger<OwnerNotificationGate>.Instance);
        var handler = new SendDocumentFinalEmailHandler(
            _store, _markers, _suppressions, gate, _mail, _events, config, new WaTelemetryReporter(new CapturingLogger<WaTelemetryReporter>(), [1, 2, 3]),
            NullLogger<SendDocumentFinalEmailHandler>.Instance, _tokens, _root, new FixedTime(AlbumWorld.Now));
        return handler.HandleAsync(same ?? Envelope(), attempt, 5, CancellationToken.None);
    }

    private static EventEnvelope Envelope() => new()
    {
        EventId = Guid.NewGuid(),
        Type = EventType.DocumentCompleted,
        Version = 1,
        OccurredAtUtc = AlbumWorld.Now.UtcDateTime,
        CorrelationId = Guid.NewGuid(),
        PartitionKey = DocumentId.ToString("n"),
        Payload = new { documentId = DocumentId, finalBlobPath = "documents/x/final.pdf" }
    };

    private static string TokenOf(EmailMessage m) => m.TextBody.Split("/sign/abcd2345/final/")[1].Split(' ')[0].Split('\n')[0];

    [Fact]
    public async Task OwnerAndEverySigner_ExactlyOneEmailEach_WithPersonalLink() // US-033-02 AC 1, AC-033-2
    {
        await Handle();

        Assert.Equal([Owner, "maria@example.com", "joao@example.com"], _mail.Sent.Select(m => m.To));
        Assert.All(_mail.Sent, m =>
        {
            Assert.Equal("Your signed document NDA is ready", m.Subject);
            Assert.Contains("https://protodrop.com/sign/abcd2345/final/", m.TextBody, StringComparison.Ordinal);
            Assert.Contains("maria@example.com — 2026-12-20 09:30 UTC", m.TextBody, StringComparison.Ordinal);
            Assert.Contains("joao@example.com — 2026-12-21 14:05 UTC", m.TextBody, StringComparison.Ordinal);
            Assert.Contains("<li", m.HtmlBody, StringComparison.Ordinal);
            Assert.DoesNotContain("{{", m.TextBody, StringComparison.Ordinal);
            Assert.DoesNotContain("{{", m.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("/unsubscribe/", m.TextBody, StringComparison.Ordinal);
        });
        Assert.Equal([OwnerId, Signer1, Signer2], _mail.Sent.Select(m => _tokens.ReadFinal(TokenOf(m), DocumentId)!.Value));
        var sent = _events.Published.Where(e => e.Type == EventType.EmailSent).ToList();
        Assert.Equal(3, sent.Count);
        Assert.All(sent, e => Assert.Contains("final_ready", System.Text.Json.JsonSerializer.Serialize(e.Payload), StringComparison.Ordinal));
        Assert.Equal(Owner, _suppressions.SenderEmail);
    }

    [Fact]
    public async Task Replay_SendsNothingMore() // US-033-02 AC 2
    {
        var envelope = Envelope();

        await Handle(same: envelope);
        await Handle(same: envelope);

        Assert.Equal(3, _mail.Sent.Count);
        Assert.Equal(
            new HashSet<string> { SendDocumentFinalEmailHandler.OwnerJobKey(DocumentId), SendDocumentFinalEmailHandler.SignerJobKey(Signer1), SendDocumentFinalEmailHandler.SignerJobKey(Signer2) },
            _markers.Marked);
    }

    [Fact]
    public async Task OwnerAlsoSigner_OneEmailForThatAddress()
    {
        _store.Context = Context(DocumentStatus.Completed, firstSigner: "ANA@example.com");

        await Handle();

        Assert.Equal(2, _mail.Sent.Count);
        Assert.Single(_mail.Sent, m => string.Equals(m.To, Owner, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task OneSendFails_OthersStillSent_ThenRethrows() // bounced alt flow
    {
        _mail.FailFor = "maria@example.com";

        await Assert.ThrowsAsync<IOException>(() => Handle());

        Assert.Equal([Owner, "joao@example.com"], _mail.Sent.Select(m => m.To));
        Assert.DoesNotContain(SendDocumentFinalEmailHandler.SignerJobKey(Signer1), _markers.Marked);
        Assert.Contains(SendDocumentFinalEmailHandler.SignerJobKey(Signer2), _markers.Marked);

        _mail.FailFor = null;
        await Handle(attempt: 2);

        Assert.Equal([Owner, "joao@example.com", "maria@example.com"], _mail.Sent.Select(m => m.To));
    }

    [Fact]
    public async Task FinalAttemptFailure_PublishesEmailFailedForThatParty()
    {
        _mail.FailFor = "maria@example.com";

        await Assert.ThrowsAsync<IOException>(() => Handle(attempt: 5));

        var failed = Assert.Single(_events.Published, e => e.Type == EventType.EmailFailed);
        Assert.Contains("maria@example.com", System.Text.Json.JsonSerializer.Serialize(failed.Payload), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Suppressed_Skipped_NoMarker() // suppressed alt flow
    {
        _suppressions.Suppressed.Add("maria@example.com");

        await Handle();

        Assert.Equal([Owner, "joao@example.com"], _mail.Sent.Select(m => m.To));
        Assert.DoesNotContain(SendDocumentFinalEmailHandler.SignerJobKey(Signer1), _markers.Marked);
    }

    [Fact]
    public async Task OwnerOptedOut_OwnerSkipped_SignersStillSent()
    {
        _flags.Values[FeatureGates.EmailSettings] = true;
        _notifications.Stored[OwnerId] = false;

        await Handle();

        Assert.Equal(["maria@example.com", "joao@example.com"], _mail.Sent.Select(m => m.To));
        Assert.DoesNotContain(SendDocumentFinalEmailHandler.OwnerJobKey(DocumentId), _markers.Marked);
    }

    [Theory]
    [InlineData(DocumentStatus.Sending)]
    [InlineData(DocumentStatus.Voided)]
    [InlineData(DocumentStatus.Draft)]
    public async Task NotCompleted_SendsNothing(byte status)
    {
        _store.Context = Context(status);

        await Handle();

        Assert.Empty(_mail.Sent);
        Assert.Empty(_markers.Marked);
    }

    [Fact]
    public async Task MissingDocument_SendsNothing()
    {
        _store.Context = null;

        await Handle();

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task TitleCannotInjectPlaceholder()
    {
        _store.Context = Context(DocumentStatus.Completed, title: "{{CtaUrl}}<b>");

        await Handle();

        Assert.Contains("<h1>{{CtaUrl}}&lt;b&gt;</h1>", _mail.Sent[0].HtmlBody, StringComparison.Ordinal);
        Assert.StartsWith("{{CtaUrl}}<b>", _mail.Sent[0].TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingSecret_Throws()
    {
        _secret = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handle());
    }

    private sealed class StubFlagResolver : IFlagResolver
    {
        public Dictionary<string, object> Values { get; } = [];

        public Task<T> ResolveFlag<T>(string key, T defaultValue, CancellationToken cancellationToken) =>
            Task.FromResult(Values.TryGetValue(key, out var v) && v is T typed ? typed : defaultValue);
    }

    private sealed class Store : IDocumentSignerEmailStore
    {
        public DocumentSignerEmailContext? Context { get; set; }
        public Task<DocumentSignerEmailContext?> GetAsync(Guid documentId, CancellationToken ct) => Task.FromResult(Context);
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
            if (FailFor is not null && message.To == FailFor) throw new IOException("send failed");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
