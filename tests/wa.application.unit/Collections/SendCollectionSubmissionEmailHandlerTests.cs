using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.unit.EmailSettings;
using wa.application.UseCases.Collections;
using wa.application.UseCases.EmailSettings;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>
/// CHORE-collector-new-submission-email (F-COL-005, FR-029-5/7, TA-5.2, TA-6.7 #7, TA-9.4): SendCollectionSubmissionEmailHandler — the collector
/// "new submission" email, durable per-entry dedup, owner gate, suppression, placeholder safety and the retry / final-failure path.
/// </summary>
public sealed class SendCollectionSubmissionEmailHandlerTests : IDisposable
{
    private const string Owner = "owner@example.com";
    private const string Secret = "unit-test-secret-0123456789abcdef0123456789abcdef";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wa-submission-tpl-" + Guid.NewGuid().ToString("n"));
    private readonly Guid _collectionId = Guid.NewGuid();
    private readonly Guid _entryId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();

    public SendCollectionSubmissionEmailHandlerTests()
    {
        var dir = Path.Combine(_root, SendCollectionSubmissionEmailHandler.Folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "en.html"),
            "<p>{{CollectionTitle}}{{#Name}} from {{ContributorName}}{{/Name}}.</p><a href=\"{{CtaUrl}}\">Open {{CollectionTitle}}</a>{{#Unsubscribe}}<a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>{{/Unsubscribe}}");
        File.WriteAllText(Path.Combine(dir, "en.txt"),
            "{{CollectionTitle}}{{#Name}} from {{ContributorName}}{{/Name}}. {{CtaUrl}}{{#Unsubscribe}} Unsubscribe: {{UnsubscribeUrl}}{{/Unsubscribe}}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private CollectionSubmissionEmailContext Context(string? name = "Maria", string title = "Client onboarding") =>
        new(_entryId, name, title, _ownerId, Owner);

    private sealed class Rig
    {
        public StubCollectionEmailStore Store { get; } = new();
        public StubEmailStore Suppressions { get; } = new();
        public StubEmailSender Sender { get; } = new();
        public RecordingPublisher Events { get; } = new();
        public StubEmailNotificationsStore Notifications { get; } = new();
        public StubFlagResolver Flags { get; } = new();
        public CapturingLogger<SendCollectionSubmissionEmailHandler> Log { get; } = new();

        public SendCollectionSubmissionEmailHandler Handler(string root)
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Wa:Url:Public"] = "https://protodrop.com",
                ["Wa:Email:FromAddress"] = "no-reply@protodrop.com",
                ["Wa:Jwt:Secret"] = Secret
            }).Build();
            var gate = new OwnerNotificationGate(Notifications, Flags, NullLogger<OwnerNotificationGate>.Instance);
            return new SendCollectionSubmissionEmailHandler(
                Store, Suppressions, gate, Sender, Events, config,
                new WaTelemetryReporter(new CapturingLogger<WaTelemetryReporter>(), [1, 2, 3]), Log, root, TimeProvider.System);
        }
    }

    private EventEnvelope Envelope(Guid? eventId = null, bool withEntry = true) => new()
    {
        EventId = eventId ?? Guid.NewGuid(),
        Type = EventType.CollectionEntryCreated,
        Version = 1,
        OccurredAtUtc = DateTime.UtcNow,
        CorrelationId = Guid.NewGuid(),
        PartitionKey = _entryId.ToString("n"),
        Payload = withEntry
            ? new { collectionId = _collectionId, entryId = _entryId, senderEmail = (string?)null, sizeBytes = 10L, fileCount = 1 }
            : new { collectionId = _collectionId }
    };

    private static JsonElement Payload(EventEnvelope env)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task NewEntry_WithName_SendsOneEmailToCollector()
    {
        var rig = new Rig { Store = { Context = Context() } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Equal(Owner, sent.To);
        Assert.Equal("no-reply@protodrop.com", sent.From);
        Assert.Null(sent.ReplyTo);
        Assert.Equal("New submission to Client onboarding from Maria", sent.Subject);
        Assert.Contains($"https://protodrop.com/collections/{_collectionId:n}", sent.HtmlBody);
        Assert.Contains("/unsubscribe/", sent.HtmlBody);
        Assert.Contains(" from Maria", sent.HtmlBody);
        Assert.DoesNotContain('!', sent.Subject);
        Assert.DoesNotContain('!', sent.TextBody);
        Assert.Contains(SendCollectionSubmissionEmailHandler.NotifiedJobKey(_entryId), rig.Store.Marked);

        var env = Assert.Single(rig.Events.Published);
        Assert.Equal(EventType.EmailSent, env.Type);
        var payload = Payload(env);
        Assert.Equal("collection_new_submission", payload.GetProperty("kind").GetString());
        Assert.Equal(_entryId, payload.GetProperty("entryId").GetGuid());
        Assert.Equal(_collectionId, payload.GetProperty("collectionId").GetGuid());
        Assert.Equal(1, payload.GetProperty("attempt").GetInt32());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task NewEntry_WithoutName_UsesNoNameSubject(string? name)
    {
        var rig = new Rig { Store = { Context = Context(name) } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Equal("New submission to Client onboarding", sent.Subject);
        Assert.DoesNotContain(" from ", sent.HtmlBody);
        Assert.DoesNotContain(" from ", sent.TextBody);
    }

    [Fact]
    public async Task Replay_SameEnvelope_SendsExactlyOnce()
    {
        var rig = new Rig { Store = { Context = Context() } };
        var handler = rig.Handler(_root);
        var envelope = Envelope();

        await handler.HandleAsync(envelope, 1, 5, default);
        await handler.HandleAsync(envelope, 1, 5, default);

        Assert.Single(rig.Sender.Sent);
        Assert.Single(rig.Events.Published);
    }

    [Fact]
    public async Task SecondEventForSameEntry_SendsNothing()
    {
        var rig = new Rig { Store = { Context = Context() } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);
        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default); // new instance + new event id, same entry

        Assert.Single(rig.Sender.Sent);
    }

    [Fact]
    public async Task SuppressedCollector_SendsNothing_NoMarker()
    {
        var rig = new Rig { Store = { Context = Context() } };
        rig.Suppressions.SuppressedFor = Owner;

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        Assert.Equal(Owner, rig.Suppressions.LastSenderEmail);
        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Store.Marked);
        Assert.Empty(rig.Events.Published);
    }

    [Fact]
    public async Task OwnerMutedNotifications_SendsNothing()
    {
        var rig = new Rig { Store = { Context = Context() } };
        rig.Flags.Values[FeatureGates.EmailSettings] = true;
        rig.Notifications.Stored[_ownerId] = false;

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Store.Marked);
        Assert.Empty(rig.Events.Published);
    }

    [Fact]
    public async Task OwnerEnabledNotifications_SendsOne()
    {
        var rig = new Rig { Store = { Context = Context() } };
        rig.Flags.Values[FeatureGates.EmailSettings] = true;
        rig.Notifications.Stored[_ownerId] = true;

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        Assert.Single(rig.Sender.Sent);
    }

    [Fact]
    public async Task EntryNotFound_LogsIdOnly()
    {
        var rig = new Rig();

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Store.Marked);
        Assert.True(rig.Log.Mentions(_entryId.ToString()));
    }

    [Fact]
    public async Task InvalidPayload_SendsNothing()
    {
        var rig = new Rig { Store = { Context = Context() } };

        await rig.Handler(_root).HandleAsync(Envelope(withEntry: false), 1, 5, default);

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Store.Marked);
        Assert.Equal(0, rig.Store.GetCalls);
    }

    [Fact]
    public async Task Name_CannotInjectPlaceholder()
    {
        var rig = new Rig { Store = { Context = Context(name: "{{CollectionTitle}}") } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Contains("from {{CollectionTitle}}", sent.HtmlBody);
        Assert.Contains("from {{CollectionTitle}}", sent.TextBody);
    }

    [Fact]
    public async Task Name_IsHtmlEncoded_InHtmlOnly()
    {
        var rig = new Rig { Store = { Context = Context(name: "<b>x</b>") } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Contains("&lt;b&gt;x&lt;/b&gt;", sent.HtmlBody);
        Assert.DoesNotContain("<b>", sent.HtmlBody);
        Assert.Contains("<b>x</b>", sent.TextBody);
    }

    [Fact]
    public async Task ControlCharacters_AreFlattenedInSubject()
    {
        var rig = new Rig { Store = { Context = Context(name: "Ma\r\nria", title: "Client\r\nonboarding") } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.DoesNotContain('\r', sent.Subject);
        Assert.DoesNotContain('\n', sent.Subject);
    }

    [Fact]
    public async Task SendFails_BeforeFinalAttempt_Rethrows_NoMarker_NoEvents()
    {
        var rig = new Rig { Store = { Context = Context() } };
        rig.Sender.ThrowOnSend = new InvalidOperationException("smtp down");

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Handler(_root).HandleAsync(Envelope(), 2, 5, default));

        Assert.Empty(rig.Store.Marked);
        Assert.Empty(rig.Events.Published);
    }

    [Fact]
    public async Task SendFails_FinalAttempt_PublishesEmailFailed_ThenRethrows()
    {
        var rig = new Rig { Store = { Context = Context() } };
        rig.Sender.ThrowOnSend = new InvalidOperationException("smtp down");

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Handler(_root).HandleAsync(Envelope(), 5, 5, default));

        Assert.Empty(rig.Store.Marked);
        var env = Assert.Single(rig.Events.Published);
        Assert.Equal(EventType.EmailFailed, env.Type);
        var payload = Payload(env);
        Assert.Equal("collection_new_submission", payload.GetProperty("kind").GetString());
        Assert.Equal(5, payload.GetProperty("attempt").GetInt32());
    }

    [Fact]
    public async Task Logs_NeverCarryAddressOrName()
    {
        var happy = new Rig { Store = { Context = Context() } };
        await happy.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var failing = new Rig { Store = { Context = Context() } };
        failing.Sender.ThrowOnSend = new InvalidOperationException("smtp down");
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Handler(_root).HandleAsync(Envelope(), 5, 5, default));

        foreach (var rig in new[] { happy, failing })
        {
            Assert.False(rig.Log.Mentions(Owner));
            Assert.False(rig.Log.Mentions("Maria"));
            Assert.False(rig.Log.Mentions("Client onboarding"));
        }
    }

    [Fact]
    public void MissingTemplates_CtorThrows()
    {
        var rig = new Rig();
        Assert.Throws<InvalidOperationException>(() => rig.Handler(Path.Combine(_root, "nope")));
    }

    private sealed class StubCollectionEmailStore : ICollectionEmailStore
    {
        public CollectionSubmissionEmailContext? Context { get; set; }
        public HashSet<string> Marked { get; } = [];
        public int GetCalls { get; private set; }

        public Task<CollectionSubmissionEmailContext?> GetSubmissionAsync(Guid collectionId, Guid entryId, CancellationToken ct)
        {
            GetCalls++;
            return Task.FromResult(Context);
        }

        public Task<CollectionEntryEmailContext?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> WasNotifiedAsync(string markerKey, CancellationToken ct) => Task.FromResult(Marked.Contains(markerKey));

        public Task MarkNotifiedAsync(string markerKey, DateTime nowUtc, CancellationToken ct)
        {
            Marked.Add(markerKey);
            return Task.CompletedTask;
        }
    }

    private sealed class StubEmailStore : IEmailStore
    {
        public string? SuppressedFor { get; set; }
        public string? LastSenderEmail { get; private set; }

        public Task<IReadOnlySet<string>> GetSuppressedAddressesAsync(IReadOnlyCollection<string> addresses, string? senderEmail, CancellationToken ct)
        {
            LastSenderEmail = senderEmail;
            IReadOnlySet<string> result = SuppressedFor is not null && senderEmail == SuppressedFor
                ? new HashSet<string>(addresses, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>();
            return Task.FromResult(result);
        }

        public Task<EmailTransferContext?> GetTransferWithFilesAsync(Guid transferId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<EmailRecipient>> GetRecipientsAsync(Guid transferId, CancellationToken ct) => throw new NotSupportedException();
        public Task MarkNotifiedAsync(IReadOnlyCollection<Guid> recipientIds, DateTime notifiedAtUtc, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubEmailSender : IEmailSender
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

    private sealed class StubFlagResolver : IFlagResolver
    {
        public Dictionary<string, object> Values { get; } = [];

        public Task<T> ResolveFlag<T>(string key, T defaultValue, CancellationToken cancellationToken) =>
            Task.FromResult(Values.TryGetValue(key, out var v) && v is T typed ? typed : defaultValue);
    }
}
