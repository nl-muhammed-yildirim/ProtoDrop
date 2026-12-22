using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>
/// US-029-02 (FR-029-2/5/6, AC-029-1/3/4/5, EC-029-2): SendCollectionStatusEmailHandler — the contributor "submission complete" email,
/// durable per-transition dedup (US-029-03: declined / accepted too), collector-scoped suppression, unsubscribe link and the retry / final-failure path.
/// </summary>
public sealed partial class SendCollectionStatusEmailHandlerTests : IDisposable
{
    private const string Contributor = "contributor@example.com";
    private const string Owner = "owner@example.com";
    private const string Secret = "unit-test-secret-0123456789abcdef0123456789abcdef";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wa-collection-tpl-" + Guid.NewGuid().ToString("n"));
    private readonly Guid _collectionId = Guid.NewGuid();
    private readonly Guid _entryId = Guid.NewGuid();

    public SendCollectionStatusEmailHandlerTests()
    {
        Write("collection-done",
            "<p>{{CollectionTitle}}</p><a href=\"{{CtaUrl}}\">Open {{CollectionTitle}}</a>{{#Unsubscribe}}<a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>{{/Unsubscribe}}",
            "{{CollectionTitle}} {{CtaUrl}}{{#Unsubscribe}} Unsubscribe: {{UnsubscribeUrl}}{{/Unsubscribe}}");
        Write("collection-declined",
            "<p>{{CollectionTitle}}</p><a href=\"{{CtaUrl}}\">Resubmit</a>{{#Unsubscribe}}<a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>{{/Unsubscribe}}",
            "{{CollectionTitle}} Resubmit: {{CtaUrl}}{{#Unsubscribe}} Unsubscribe: {{UnsubscribeUrl}}{{/Unsubscribe}}");
        Write("collection-accepted",
            "<p>{{CollectionTitle}}</p>{{#Unsubscribe}}<a href=\"{{UnsubscribeUrl}}\">Unsubscribe</a>{{/Unsubscribe}}",
            "{{CollectionTitle}}{{#Unsubscribe}} Unsubscribe: {{UnsubscribeUrl}}{{/Unsubscribe}}");
    }

    private void Write(string folder, string html, string txt)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "en.html"), html);
        File.WriteAllText(Path.Combine(dir, "en.txt"), txt);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private CollectionEntryEmailContext Context(string? contributor = Contributor, byte status = CollectionEntryStatus.Done, string title = "Client onboarding") =>
        new(_entryId, contributor, status, title, "abcd2345", Owner);

    private sealed class Rig
    {
        public StubCollectionEmailStore Store { get; } = new();
        public StubEmailStore Suppressions { get; } = new();
        public StubEmailSender Sender { get; } = new();
        public RecordingPublisher Events { get; } = new();
        public CapturingLogger<SendCollectionStatusEmailHandler> Log { get; } = new();

        public SendCollectionStatusEmailHandler Handler(string root, bool withSecret = true)
        {
            var settings = new Dictionary<string, string?>
            {
                ["Wa:Url:Public"] = "https://protodrop.com",
                ["Wa:Email:FromAddress"] = "no-reply@protodrop.com"
            };
            if (withSecret) settings["Wa:Jwt:Secret"] = Secret;
            var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            return new SendCollectionStatusEmailHandler(
                Store, Suppressions, Sender, Events, config,
                new WaTelemetryReporter(new CapturingLogger<WaTelemetryReporter>(), [1, 2, 3]), Log, root, TimeProvider.System);
        }
    }

    private EventEnvelope Envelope(string to = "done", Guid? collectionId = null, Guid? eventId = null) => new()
    {
        EventId = eventId ?? Guid.NewGuid(),
        Type = EventType.CollectionEntryStatusChanged,
        Version = 1,
        OccurredAtUtc = DateTime.UtcNow,
        CorrelationId = Guid.NewGuid(),
        PartitionKey = _entryId.ToString("n"),
        Payload = new { collectionId = collectionId ?? _collectionId, entryId = _entryId, from = "received", to }
    };

    private static JsonElement Payload(EventEnvelope env)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task Done_WithContributorEmail_SendsOneCompleteEmail()
    {
        var rig = new Rig { Store = { Context = Context() } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Equal(Contributor, sent.To);
        Assert.Equal("no-reply@protodrop.com", sent.From);
        Assert.Null(sent.ReplyTo);
        Assert.Equal("Your submission to Client onboarding is complete.", sent.Subject);
        Assert.Contains("https://protodrop.com/collect/abcd2345", sent.HtmlBody);
        Assert.Contains("Open Client onboarding", sent.HtmlBody);
        Assert.DoesNotContain('!', sent.Subject);
        Assert.DoesNotContain('!', sent.TextBody);
        Assert.Contains(CollectionStatusEmails.NotifiedJobKey(_entryId, CollectionEntryStatus.Done, Guid.Empty), rig.Store.Marked);

        var env = Assert.Single(rig.Events.Published);
        Assert.Equal(EventType.EmailSent, env.Type);
        Assert.Equal(_entryId.ToString("n"), env.PartitionKey);
        var payload = Payload(env);
        Assert.Equal("collection_done", payload.GetProperty("kind").GetString());
        Assert.Equal(_entryId, payload.GetProperty("entryId").GetGuid());
        Assert.Equal(_collectionId, payload.GetProperty("collectionId").GetGuid());
        Assert.Equal(1, payload.GetProperty("attempt").GetInt32());
        Assert.Equal(Contributor, payload.GetProperty("to").GetString());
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
    public async Task Replay_NewHandlerInstance_StillOnce()
    {
        var rig = new Rig { Store = { Context = Context() } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);
        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default); // new instance + new event id, same (entry, status)

        Assert.Single(rig.Sender.Sent);
    }

    [Fact]
    public async Task NoContributorEmail_NothingSentMarkedPublishedOrLogged()
    {
        var rig = new Rig { Store = { Context = Context(contributor: null) } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Store.Marked);
        Assert.Empty(rig.Events.Published);
        Assert.Empty(rig.Log.Entries);
    }

    [Fact]
    public async Task SuppressedForCollector_NoEmail()
    {
        var rig = new Rig { Store = { Context = Context() } };
        rig.Suppressions.SuppressedFor = Owner;

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Store.Marked);
        Assert.Empty(rig.Events.Published);
        Assert.Equal(Owner, rig.Suppressions.LastSenderEmail);
    }

    [Fact]
    public async Task Declined_SendsResubmitEmail()
    {
        var rig = new Rig { Store = { Context = Context(status: CollectionEntryStatus.Declined) } };
        var envelope = Envelope("declined");

        await rig.Handler(_root).HandleAsync(envelope, 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Equal("Your submission to Client onboarding was declined — you can resubmit.", sent.Subject);
        Assert.Contains("https://protodrop.com/collect/abcd2345?resubmit", sent.HtmlBody);
        Assert.Contains("https://protodrop.com/collect/abcd2345?resubmit", sent.TextBody);
        Assert.Contains(">Resubmit<", sent.HtmlBody);
        Assert.DoesNotContain('!', sent.Subject);
        Assert.DoesNotContain('!', sent.TextBody);
        Assert.Contains(CollectionStatusEmails.NotifiedJobKey(_entryId, CollectionEntryStatus.Declined, envelope.EventId), rig.Store.Marked);
        var env = Assert.Single(rig.Events.Published);
        Assert.Equal("collection_declined", Payload(env).GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Accepted_SendsInformationalEmail_WithoutCta()
    {
        var rig = new Rig { Store = { Context = Context(status: CollectionEntryStatus.Accepted) } };

        await rig.Handler(_root).HandleAsync(Envelope("accepted"), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Equal("Your submission to Client onboarding was accepted.", sent.Subject);
        Assert.DoesNotContain("/collect/", sent.HtmlBody);
        var env = Assert.Single(rig.Events.Published);
        Assert.Equal("collection_accepted", Payload(env).GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Declined_ReplaySameEnvelope_NewHandler_SendsOnce()
    {
        var rig = new Rig { Store = { Context = Context(status: CollectionEntryStatus.Declined) } };
        var envelope = Envelope("declined");

        await rig.Handler(_root).HandleAsync(envelope, 1, 5, default);
        await rig.Handler(_root).HandleAsync(envelope, 1, 5, default);

        Assert.Single(rig.Sender.Sent);
    }

    [Fact]
    public async Task DeclineAcceptDecline_EachTransitionInto_EmailsOnce()
    {
        var rig = new Rig { Store = { Context = Context(status: CollectionEntryStatus.Declined) } };
        var handler = rig.Handler(_root);
        var env1 = Envelope("declined");
        var env2 = Envelope("accepted");
        var env3 = Envelope("declined");

        await handler.HandleAsync(env1, 1, 5, default);
        Assert.Single(rig.Sender.Sent);

        rig.Store.Context = Context(status: CollectionEntryStatus.Accepted);
        await handler.HandleAsync(env2, 1, 5, default);
        Assert.Equal(2, rig.Sender.Sent.Count);

        rig.Store.Context = Context(status: CollectionEntryStatus.Declined);
        await handler.HandleAsync(env3, 1, 5, default);
        Assert.Equal(3, rig.Sender.Sent.Count);

        await handler.HandleAsync(env3, 1, 5, default);
        await handler.HandleAsync(env1, 1, 5, default);
        Assert.Equal(3, rig.Sender.Sent.Count);

        Assert.Equal(
            [
                "Your submission to Client onboarding was declined — you can resubmit.",
                "Your submission to Client onboarding was accepted.",
                "Your submission to Client onboarding was declined — you can resubmit."
            ],
            rig.Sender.Sent.Select(m => m.Subject));
    }

    [Fact]
    public async Task DeclinedEvent_AfterEntryAccepted_Skipped()
    {
        var rig = new Rig { Store = { Context = Context(status: CollectionEntryStatus.Accepted) } };

        await rig.Handler(_root).HandleAsync(Envelope("declined"), 1, 5, default);

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Store.Marked);
    }

    [Fact]
    public async Task StatusMovedOn_NoEmail()
    {
        var rig = new Rig { Store = { Context = Context(status: CollectionEntryStatus.Accepted) } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Store.Marked);
    }

    [Fact]
    public async Task TransientFailure_SameEnvelopeRedelivered_SendsOnAttempt2()
    {
        var rig = new Rig { Store = { Context = Context() } };
        var handler = rig.Handler(_root);
        var envelope = Envelope();
        rig.Sender.ThrowOnSend = new InvalidOperationException("outage");

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(envelope, 1, 5, default));
        Assert.Empty(rig.Store.Marked);
        Assert.Empty(rig.Events.Published);

        rig.Sender.ThrowOnSend = null;
        await handler.HandleAsync(envelope, 2, 5, default); // same event id: must not be swallowed

        Assert.Single(rig.Sender.Sent);
        var env = Assert.Single(rig.Events.Published);
        Assert.Equal(EventType.EmailSent, env.Type);
        Assert.Equal(2, Payload(env).GetProperty("attempt").GetInt32());
    }

    [Fact]
    public async Task FinalAttemptFailure_EmailFailed_AndRethrows()
    {
        var rig = new Rig { Store = { Context = Context() } };
        rig.Sender.ThrowOnSend = new InvalidOperationException("outage");

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Handler(_root).HandleAsync(Envelope(), 5, 5, default));

        var env = Assert.Single(rig.Events.Published);
        Assert.Equal(EventType.EmailFailed, env.Type);
        var payload = Payload(env);
        Assert.Equal("InvalidOperationException", payload.GetProperty("reason").GetString());
        Assert.Equal(Contributor, payload.GetProperty("to").GetString());
        Assert.Equal("collection_done", payload.GetProperty("kind").GetString());
        Assert.Equal(5, payload.GetProperty("attempt").GetInt32());
        Assert.Empty(rig.Store.Marked);
    }

    [Fact]
    public async Task Title_IsHtmlEncoded_InHtml_RawInText_AndCannotInjectPlaceholders()
    {
        const string title = "<b>A & B</b> {{CtaUrl}}";
        var rig = new Rig { Store = { Context = Context(title: title) } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.Contains("&lt;b&gt;A &amp; B&lt;/b&gt; {{CtaUrl}}", sent.HtmlBody);
        Assert.Contains(title, sent.TextBody);
    }

    [Fact]
    public async Task WithSecret_UnsubscribeUrlVerifiesToContributorAndCollector()
    {
        var rig = new Rig { Store = { Context = Context() } };

        await rig.Handler(_root).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        var token = TokenPattern().Match(sent.HtmlBody).Groups[1].Value;
        var verified = UnsubscribeToken.Verify(token, Encoding.UTF8.GetBytes(Secret));
        Assert.NotNull(verified);
        Assert.Equal(Contributor, verified.Value.Address);
        Assert.Equal(Owner, verified.Value.SenderEmail);
        Assert.Contains("/unsubscribe/", sent.TextBody);
    }

    [Fact]
    public async Task WithoutSecret_NoUnsubscribeSection()
    {
        var rig = new Rig { Store = { Context = Context() } };

        await rig.Handler(_root, withSecret: false).HandleAsync(Envelope(), 1, 5, default);

        var sent = Assert.Single(rig.Sender.Sent);
        Assert.DoesNotContain("Unsubscribe", sent.HtmlBody);
        Assert.DoesNotContain("Unsubscribe", sent.TextBody);
    }

    [Fact]
    public async Task InvalidPayload_And_EntryNotFound_NoEmail()
    {
        var rig = new Rig { Store = { Context = null } };
        var handler = rig.Handler(_root);

        await handler.HandleAsync(Envelope(to: "bogus"), 1, 5, default);
        await handler.HandleAsync(Envelope(), 1, 5, default); // store returns null

        Assert.Empty(rig.Sender.Sent);
        Assert.Empty(rig.Events.Published);
        Assert.Equal(2, rig.Log.Entries.Count);
    }

    [Fact]
    public void MissingTemplates_CtorThrows()
    {
        var rig = new Rig();
        Assert.Throws<InvalidOperationException>(() => rig.Handler(Path.Combine(_root, "nope")));
    }

    [GeneratedRegex("/unsubscribe/([^\"<\\s]+)")]
    private static partial Regex TokenPattern();

    private sealed class StubCollectionEmailStore : ICollectionEmailStore
    {
        public CollectionEntryEmailContext? Context { get; set; }
        public HashSet<string> Marked { get; } = [];
        public int GetCalls { get; private set; }

        public Task<CollectionEntryEmailContext?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct)
        {
            GetCalls++;
            return Task.FromResult(Context);
        }

        public Task<CollectionSubmissionEmailContext?> GetSubmissionAsync(Guid collectionId, Guid entryId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> WasNotifiedAsync(string markerKey, CancellationToken ct) =>
            Task.FromResult(Marked.Contains(markerKey));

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
}
