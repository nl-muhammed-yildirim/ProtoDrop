using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02 (TA-5.2, TA-9.4): the organization invite email.</summary>
public sealed class SendOrgInviteEmailHandlerTests : IDisposable
{
    private const string To = "maria@example.com";
    private const string Token = "dG9rZW4=";
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wa-org-tpl-" + Guid.NewGuid().ToString("n"));
    private readonly Guid _org = Guid.NewGuid();
    private readonly Guid _invite = Guid.NewGuid();
    private readonly InviteStore _store = new();
    private readonly Markers _markers = new();
    private readonly Suppressions _suppressions = new();
    private string? _secret = "unit-test-secret-0123456789abcdef";
    private const string Inviter = "admin@example.com";
    private readonly Mail _mail = new();
    private readonly CapturingPublisher _events = new();

    public SendOrgInviteEmailHandlerTests()
    {
        var dir = Path.Combine(_root, SendOrgInviteEmailHandler.Folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "en.html"), "<p>{{OrgName}} until {{ExpiresOn}}</p><a href=\"{{CtaUrl}}\">Join</a><a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>");
        File.WriteAllText(Path.Combine(dir, "en.txt"), "{{OrgName}} until {{ExpiresOn}} {{CtaUrl}} {{UnsubscribeUrl}}");
        _store.Context = Context();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static OrgInviteEmailContext Context(string name = "Acme") => new(To, name, Now.UtcDateTime.AddDays(7), null, Inviter);

    private Task Handle(int attempt = 1, object? payload = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Wa:Url:Public"] = "https://protodrop.com", ["Wa:Jwt:Secret"] = _secret }).Build();
        var handler = new SendOrgInviteEmailHandler(
            _store, _markers, _suppressions, _mail, _events, config, new WaTelemetryReporter(new CapturingLogger<WaTelemetryReporter>(), [1, 2, 3]),
            NullLogger<SendOrgInviteEmailHandler>.Instance, _root, new ManualTimeProvider(Now));
        return handler.HandleAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.OrgMemberInvited,
            Version = 1,
            OccurredAtUtc = Now.UtcDateTime,
            CorrelationId = Guid.NewGuid(),
            PartitionKey = _org.ToString("n"),
            Payload = payload ?? new { orgId = _org, inviteId = _invite, token = Token }
        }, attempt, 3, CancellationToken.None);
    }

    [Fact]
    public async Task Sends_LinkNameExpiry_AndReportsSent()
    {
        _store.Context = Context("A <b> team");

        await Handle();

        var mail = Assert.Single(_mail.Sent);
        Assert.Equal(To, mail.To);
        Assert.Contains($"https://protodrop.com/orgs/invite?token={Uri.EscapeDataString(Token)}", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("2 January 2027", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("A &lt;b&gt; team", mail.HtmlBody, StringComparison.Ordinal);
        Assert.Equal(EventType.EmailSent, Assert.Single(_events.Published).Type);

        var unsubscribe = "https://protodrop.com/unsubscribe/";
        Assert.Contains(unsubscribe, mail.TextBody, StringComparison.Ordinal);
        Assert.Contains(unsubscribe, mail.HtmlBody, StringComparison.Ordinal);
        var token = mail.TextBody[(mail.TextBody.IndexOf(unsubscribe, StringComparison.Ordinal) + unsubscribe.Length)..].Trim();
        var verified = UnsubscribeToken.Verify(token, System.Text.Encoding.UTF8.GetBytes(_secret!));
        Assert.Equal((To, Inviter), verified);
    }

    [Fact]
    public async Task AddressSuppressedForInviter_SendsNothing()
    {
        _suppressions.Suppress = true;

        await Handle();

        Assert.Empty(_mail.Sent);
        Assert.Equal(Inviter, _suppressions.LastSender);
        Assert.Empty(_markers.Marked);
    }

    [Fact]
    public async Task MissingSecret_Throws()
    {
        _secret = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handle());
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task SecondDelivery_SendsNothing()
    {
        await Handle();
        await Handle();

        Assert.Single(_mail.Sent);
    }

    [Theory]
    [InlineData("redeemed")]
    [InlineData("expired")]
    [InlineData("gone")]
    public async Task UnusableInvite_SendsNothing(string why)
    {
        _store.Context = why switch
        {
            "redeemed" => Context() with { RedeemedAtUtc = Now.UtcDateTime },
            "expired" => Context() with { ExpiresAtUtc = Now.UtcDateTime },
            _ => null
        };

        await Handle();

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task InvalidPayload_SendsNothing()
    {
        await Handle(payload: new { orgId = _org });

        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task FinalAttemptFails_EmailFailedPublished()
    {
        _mail.Throw = true;

        await Assert.ThrowsAsync<IOException>(() => Handle(attempt: 3));

        Assert.Equal(EventType.EmailFailed, Assert.Single(_events.Published).Type);
        Assert.Empty(_markers.Marked);
    }

    private sealed class InviteStore : IOrgInviteEmailStore
    {
        public OrgInviteEmailContext? Context { get; set; }
        public Task<OrgInviteEmailContext?> GetAsync(Guid inviteId, CancellationToken ct) => Task.FromResult(Context);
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
        public string? LastSender { get; private set; }

        public Task<IReadOnlySet<string>> GetSuppressedAddressesAsync(IReadOnlyCollection<string> addresses, string? senderEmail, CancellationToken ct)
        {
            LastSender = senderEmail;
            return Task.FromResult<IReadOnlySet<string>>(Suppress ? new HashSet<string>(addresses) : new HashSet<string>());
        }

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
