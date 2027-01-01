using Microsoft.Extensions.Logging;
using Xunit;
using wa.application.Ports;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Billing;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Documents;
using wa.application.UseCases.EmailSettings;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.workers.unit.Email;

/// <summary>
/// US-046-02 (FR-046-4, AC-046-3): the owner email setting mutes OWNER notifications only. Closed lists — a new email
/// handler, template folder or event type fails here until its author classifies it explicitly.
/// </summary>
public class EmailAudienceClassificationTests
{
    private const string Recipient = "recipient"; // governed by per-sender EmailSuppression (F-TRF-006), never the sender's setting
    private const string Auth = "auth";
    private const string Billing = "billing";     // money emails must arrive
    private const string Owner = "owner";         // must call OwnerNotificationGate.MaySendAsync (FR-046-3)
    private const string None = "none";

    private static readonly Dictionary<Type, string> Handlers = new()
    {
        [typeof(SendNotificationEmailsHandler)] = Recipient,
        [typeof(SendMagicLinkEmailHandler)] = Auth,
        [typeof(SendForgotPasswordEmailHandler)] = Auth,
        [typeof(SendBillingEmailHandler)] = Billing,
        [typeof(SendCollectionStatusEmailHandler)] = Recipient,
        [typeof(SendCollectionSubmissionEmailHandler)] = Owner,
        [typeof(SendAlbumContributorInviteEmailHandler)] = Recipient,
        [typeof(SendAlbumShareEmailHandler)] = Recipient,
        [typeof(SendDocumentSignerEmailHandler)] = Recipient,
        [typeof(SendOrgInviteEmailHandler)] = Recipient, // US-040-02: the invitee may have no account
        [typeof(SendDocumentFinalEmailHandler)] = Owner, // US-033-02: the sender's final_ready takes the owner gate
    };

    private static readonly Dictionary<string, string> TemplateFolders = new()
    {
        ["transfer"] = Recipient,
        ["magic-link"] = Auth,
        ["forgot-password"] = Auth,
        ["billing-payment-failed"] = Billing,
        ["billing-grace-ended"] = Billing,
        ["collection-accepted"] = Recipient,
        ["collection-declined"] = Recipient,
        ["collection-done"] = Recipient,
        ["collection-new-submission"] = Owner,
        ["album-contributor-invite"] = Recipient,
        ["album-invite"] = Recipient,
        ["document-sign-request"] = Recipient,
        ["document-final-ready"] = Owner,
        ["org-invite"] = Recipient,
    };

    // Tripwire: EmailEnvelopeDispatcher.DispatchAsync's switch is private — this table forces a decision per new EventType member.
    private static readonly Dictionary<EventType, string> EventTypes = new()
    {
        [EventType.TransferCreated] = Recipient,
        [EventType.TransferExpired] = None,
        [EventType.TransferDeleted] = None,
        [EventType.EmailSent] = None,
        [EventType.EmailFailed] = None,
        [EventType.DownloadCompleted] = None,
        [EventType.ZipGenerated] = None,
        [EventType.UserCreated] = None,
        [EventType.AccountDeleted] = None,
        [EventType.PlanChanged] = None,
        [EventType.AdminAction] = None,
        [EventType.MagicLinkRequested] = Auth,
        [EventType.BillingEmailRequested] = Billing,
        [EventType.CollectionCreated] = None,
        [EventType.CollectionEntryCreated] = Owner, // CHORE-collector-new-submission-email (FR-029-7): collector email
        [EventType.CollectionEntryStatusChanged] = Recipient, // T-029-02/03: done, accepted, declined contributor emails
        [EventType.CollectionStatusChanged] = None, // US-028-01: no email (grace/close emails are not in scope)
        [EventType.AlbumCreated] = None, // US-034-01: no consumer yet
        [EventType.AlbumContributorInvited] = Recipient, // US-036-01: contributor invite email
        [EventType.AlbumItemAdded] = None, // US-036-01: no email
        [EventType.AlbumInvited] = Recipient, // US-035-01: album invite email
        [EventType.AlbumStatusChanged] = None, // US-036-04: no email (close notification is Phase 3)
        [EventType.DocumentCreated] = Recipient, // US-030-01: signing request to the first signer
        [EventType.DocumentSigned] = Recipient, // US-030-02: next signer in order
        [EventType.DocumentCompleted] = Owner, // US-033-02: final_ready to the sender (owner gate) and every signer
        [EventType.DocumentFinalFailed] = None,
        [EventType.OrgCreated] = None, // US-040-01: no email
        [EventType.OrgMemberInvited] = Recipient, // US-040-02: invite email to the invitee
        [EventType.SsoLogin] = None, // US-038-02: audit/telemetry only, no email
        [EventType.ScimUserSynced] = None, // US-039-01: audit/telemetry only, no email
        [EventType.ScimGroupSynced] = None, // US-039-02: audit/telemetry only, no email
        [EventType.DocumentVoided] = None, // US-030-04: no email — pending links show the voided state
    };

    [Fact]
    public void EveryEmailHandler_IsClassified()
    {
        var found = new[] { typeof(IEmailEventHandler).Assembly, typeof(EmailFunction).Assembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IEmailEventHandler).IsAssignableFrom(t))
            .OrderBy(t => t.FullName)
            .ToList();
        Assert.Equal(Handlers.Keys.OrderBy(t => t.FullName), found);
    }

    [Fact]
    public void EveryEmailSenderConsumer_IsClassified()
    {
        // Catches a future email kind that bypasses IEmailEventHandler (e.g. a timer-driven "transfer expired" taking IEmailSender directly).
        // Scans wa.application + wa.workers; the IEmailSender implementations and EmailSenderSelector live in wa.infrastructure (not scanned),
        // and any sender implementation that ever lands in these assemblies is excluded explicitly (it is a sender, not a consumer).
        var consumers = new[] { typeof(IEmailEventHandler).Assembly, typeof(EmailFunction).Assembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && !typeof(IEmailSender).IsAssignableFrom(t))
            .Where(t => t.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(IEmailSender))))
            .OrderBy(t => t.FullName)
            .ToList();
        Assert.Equal(Handlers.Keys.OrderBy(t => t.FullName), consumers);
    }

    [Fact]
    public void OnlyOwnerHandlers_TakeTheOwnerGate_NoneReadsTheColumnDirectly() // FR-046-4: recipient/auth/billing exempt by construction
    {
        foreach (var (handler, audience) in Handlers)
        {
            var deps = handler.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType).ToList();
            Assert.Equal(audience == Owner, deps.Contains(typeof(OwnerNotificationGate)));
            Assert.DoesNotContain(typeof(IEmailNotificationsStore), deps);
        }
    }

    [Fact]
    public void EmailEnvelopeDispatcher_DispatchesExactlyTheClassifiedHandlers()
    {
        var wired = typeof(EmailEnvelopeDispatcher).GetConstructors().Single().GetParameters()
            .Select(p => p.ParameterType)
            .Where(t => !typeof(ILogger).IsAssignableFrom(t))
            .OrderBy(t => t.FullName);
        Assert.Equal(Handlers.Keys.OrderBy(t => t.FullName), wired);
    }

    [Fact]
    public void EveryTemplateFolder_IsClassified()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Emails", "templates");
        var folders = Directory.GetDirectories(root).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal);
        Assert.Equal(TemplateFolders.Keys.OrderBy(n => n, StringComparer.Ordinal), folders);
    }

    [Fact]
    public void EveryEventType_IsClassified()
    {
        Assert.Equal(Enum.GetValues<EventType>().OrderBy(e => e), EventTypes.Keys.OrderBy(e => e));
        Assert.Equal([EventType.CollectionEntryCreated, EventType.DocumentCompleted], EventTypes.Where(kv => kv.Value == Owner).Select(kv => kv.Key).OrderBy(e => e)); // owner kinds: the collector new-submission email, and the sender's final_ready (US-033-02)
    }
}
