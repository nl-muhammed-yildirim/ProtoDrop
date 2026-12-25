using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.unit.Albums;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Documents;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-030-01 (AC-030-1, D-40, TA-5.2, TA-9.4): the signer request email goes to the first signer only.</summary>
public sealed class SendDocumentSignerEmailHandlerTests : IDisposable
{
    private const string Owner = "ana@example.com";
    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid DocumentId = Guid.NewGuid();
    private static readonly Guid Signer1 = Guid.NewGuid();
    private static readonly Guid Signer2 = Guid.NewGuid();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wa-doc-sign-tpl-" + Guid.NewGuid().ToString("n"));
    private readonly SignerLinkTokens _tokens = new(AlbumWorld.Key);
    private readonly AlbumEvents _events = new();
    private readonly Store _store = new();
    private readonly Markers _markers = new();
    private readonly Suppressions _suppressions = new();
    private readonly Mail _mail = new();
    private string? _secret = System.Text.Encoding.UTF8.GetString(AlbumWorld.Key);

    public SendDocumentSignerEmailHandlerTests()
    {
        var dir = Path.Combine(_root, SendDocumentSignerEmailHandler.Folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "en.html"), "<p>{{DocumentTitle}} from {{SenderName}}</p><a href=\"{{CtaUrl}}\">Sign</a><a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>");
        File.WriteAllText(Path.Combine(dir, "en.txt"), "{{DocumentTitle}} From {{SenderName}} {{CtaUrl}} {{UnsubscribeUrl}}");
        _store.Context = Context(DocumentRecipientStatus.Pending, DocumentRecipientStatus.Pending);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static DocumentRecipient R(Guid id, int order, string address, byte status) => new() { Id = id, DocumentId = DocumentId, Order = order, Address = address, Status = status };

    private static DocumentSignerEmailContext Context(byte first, byte second) => new(
        "NDA", "abcd2345", DocumentStatus.Sending, Owner, "Ana", OwnerId,
        [R(Signer1, 1, "maria@example.com", first), R(Signer2, 2, "joao@example.com", second)]);

    private Task Handle(EventEnvelope? same = null, int attempt = 1, object? payload = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Wa:Url:Public"] = "https://protodrop.com",
            ["Wa:Jwt:Secret"] = _secret
        }).Build();
        var handler = new SendDocumentSignerEmailHandler(
            _store, _markers, _suppressions, _mail, _events, config, new WaTelemetryReporter(new CapturingLogger<WaTelemetryReporter>(), [1, 2, 3]),
            NullLogger<SendDocumentSignerEmailHandler>.Instance, new Branding(), new Features(), _tokens, _root, new FixedTime(AlbumWorld.Now));
        return handler.HandleAsync(same ?? Envelope(payload ?? new { documentId = DocumentId, linkId = "abcd2345", signerCount = 2 }), attempt, 5, CancellationToken.None);
    }

    private static EventEnvelope Envelope(object payload, EventType type = EventType.DocumentCreated) => new()
    {
        EventId = Guid.NewGuid(),
        Type = type,
        Version = 1,
        OccurredAtUtc = AlbumWorld.Now.UtcDateTime,
        CorrelationId = Guid.NewGuid(),
        PartitionKey = DocumentId.ToString("n"),
        Payload = payload
    };

    [Fact]
    public async Task OnlyFirstSigner_Emailed_LinkHasToken() // AC-030-1
    {
        await Handle();

        var m = Assert.Single(_mail.Sent);
        Assert.Equal("maria@example.com", m.To);
        Assert.Equal("Ana asked you to sign NDA", m.Subject);
        Assert.Contains("https://protodrop.com/sign/abcd2345/sign/", m.TextBody, StringComparison.Ordinal);
        Assert.Contains("From Ana", m.TextBody, StringComparison.Ordinal);
        Assert.Contains("/unsubscribe/", m.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", m.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", m.HtmlBody, StringComparison.Ordinal);

        var token = m.TextBody.Split("/sign/abcd2345/sign/")[1].Split(' ')[0];
        Assert.Equal(Signer1, _tokens.Read(token));
        Assert.Equal(Owner, _suppressions.SenderEmail);
        Assert.Contains(_events.Published, e => e.Type == EventType.EmailSent);
    }

    [Fact]
    public async Task Redelivery_SendsNothingMore()
    {
        var envelope = Envelope(new { documentId = DocumentId });

        await Handle(same: envelope);
        await Handle(same: envelope);

        Assert.Single(_mail.Sent);
        Assert.Equal(["document-signer:" + Signer1.ToString("n")], _markers.Marked);
    }

    [Fact]
    public async Task Suppressed_NoSend()
    {
        _suppressions.Suppressed.Add("maria@example.com");

        await Handle();

        Assert.Empty(_mail.Sent);
    }

    [Theory]
    [InlineData(DocumentStatus.Voided)]
    [InlineData(DocumentStatus.Completed)]
    [InlineData(DocumentStatus.Draft)]
    public async Task DocumentNotSending_NoSend(byte status)
    {
        _store.Context = _store.Context! with { Status = status };

        await Handle();

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task SignedStatus_SecondPending_SendsToSecond() // the chain advance once a sign moved the document to Signed
    {
        _store.Context = Context(DocumentRecipientStatus.Signed, DocumentRecipientStatus.Pending) with { Status = DocumentStatus.Signed };

        await Handle(same: Envelope(new { documentId = DocumentId, recipientId = Signer1 }, EventType.DocumentSigned));

        var m = Assert.Single(_mail.Sent);
        Assert.Equal("joao@example.com", m.To);
    }

    [Fact]
    public async Task Voided_AfterFirstSigned_NoSend() // AC-030-4: no further signer emails
    {
        _store.Context = Context(DocumentRecipientStatus.Signed, DocumentRecipientStatus.Pending) with { Status = DocumentStatus.Voided };

        await Handle(same: Envelope(new { documentId = DocumentId, recipientId = Signer1 }, EventType.DocumentSigned));

        Assert.Empty(_mail.Sent);
        Assert.Empty(_markers.Marked);
    }

    [Fact]
    public async Task NoPendingSigner_NoSend()
    {
        _store.Context = Context(DocumentRecipientStatus.Signed, DocumentRecipientStatus.Signed);

        await Handle();

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task AfterFirstSigned_DocumentSigned_EmailsSecondOnly() // FR-030-5
    {
        _store.Context = Context(DocumentRecipientStatus.Signed, DocumentRecipientStatus.Pending);

        await Handle(same: Envelope(new { documentId = DocumentId, recipientId = Signer1 }, EventType.DocumentSigned));

        var m = Assert.Single(_mail.Sent);
        Assert.Equal("joao@example.com", m.To);
        var token = m.TextBody.Split("/sign/abcd2345/sign/")[1].Split(' ')[0];
        Assert.Equal(Signer2, _tokens.Read(token));
        Assert.Equal(["document-signer:" + Signer2.ToString("n")], _markers.Marked);
    }

    [Fact]
    public async Task FirstDeclined_ChainStops_NoEmail() // decline stops the chain
    {
        _store.Context = Context(DocumentRecipientStatus.Declined, DocumentRecipientStatus.Pending);

        await Handle(same: Envelope(new { documentId = DocumentId, recipientId = Signer1 }, EventType.DocumentSigned));

        Assert.Empty(_mail.Sent);
        Assert.Empty(_markers.Marked);
    }

    [Fact]
    public async Task DocumentSignedRedelivery_WhileFirstStillPending_NoSecondEmail()
    {
        _markers.Marked.Add("document-signer:" + Signer1.ToString("n"));

        await Handle(same: Envelope(new { documentId = DocumentId, recipientId = Signer1 }, EventType.DocumentSigned));

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task MissingDocument_OrBadPayload_SendsNothing()
    {
        _store.Context = null;
        await Handle();
        _store.Context = Context(DocumentRecipientStatus.Pending, DocumentRecipientStatus.Pending);
        await Handle(payload: new { other = 1 });

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task SendFails_Throws_NoMarker_FinalAttemptPublishesEmailFailed()
    {
        _mail.Fail = true;

        await Assert.ThrowsAsync<IOException>(() => Handle(attempt: 5));

        Assert.Empty(_markers.Marked);
        Assert.Contains(_events.Published, e => e.Type == EventType.EmailFailed && System.Text.Json.JsonSerializer.Serialize(e.Payload).Contains("\"kind\":\"document_sign_request\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TitleCannotInjectPlaceholder_AndIsEncoded()
    {
        _store.Context = _store.Context! with { Title = "{{SenderName}}<b>" };

        await Handle();

        Assert.Contains("{{SenderName}}&lt;b&gt;", _mail.Sent[0].HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoSecret_Throws()
    {
        _secret = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handle());
    }

    private sealed class Branding : ISenderBrandingStore
    {
        public Task<SenderBrandingRow?> GetAsync(Guid ownerAppUserId, CancellationToken ct) => Task.FromResult<SenderBrandingRow?>(null);
    }

    private sealed class Features : IFeaturesProvider
    {
        public Task<PlanFeatures> Resolve(string? planCode, CancellationToken cancellationToken = default) => Task.FromResult(new PlanFeatures());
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
        public bool Fail { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (Fail) throw new IOException("send failed");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
