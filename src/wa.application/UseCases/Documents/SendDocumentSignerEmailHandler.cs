using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-030-01 (FR-030-5, AC-030-1, D-40): f-email handler for <c>document.created</c> and <c>document.signed</c> (US-030-02). Emails only the signer whose turn it is
/// (<see cref="DocumentSigningChain.Current"/>) and only while the document is Sending. Audience: recipient — no <c>OwnerNotificationGate</c>; an address suppressed for the owner
/// is skipped and the email carries an unsubscribe link. Dedup is a durable JobRun marker per signer turn (see <see cref="NotifiedJobKey"/>) written
/// after a successful send, so a redelivery sends nothing twice. The From line is the US-021-02 sender line.
/// Logs carry ids only — never the address, the title or the owner name (TA-9.4).
/// </summary>
public sealed partial class SendDocumentSignerEmailHandler : IEmailEventHandler
{
    /// <summary>Kind written to the <c>email.sent</c> and <c>email.failed</c> payloads.</summary>
    public const string Kind = "document_sign_request";

    /// <summary>Template folder under the template root.</summary>
    public const string Folder = "document-sign-request";

    private readonly IDocumentSignerEmailStore _store;
    private readonly ICollectionEmailStore _markers;
    private readonly IEmailStore _suppressions;
    private readonly IEmailSender _emailSender;
    private readonly IEventPublisher _eventPublisher;
    private readonly IConfiguration _config;
    private readonly WaTelemetryReporter _telemetry;
    private readonly ILogger<SendDocumentSignerEmailHandler> _logger;
    private readonly ISenderBrandingStore _branding;
    private readonly IFeaturesProvider _features;
    private readonly SignerLinkTokens _tokens;
    private readonly TimeProvider _timeProvider;
    private readonly (string Html, string Txt) _templates;

    /// <summary>Initializes a new instance of the <see cref="SendDocumentSignerEmailHandler"/> class and loads the template.</summary>
    /// <param name="store">Reads the document context.</param>
    /// <param name="markers">Keeps the per-signer sent marker.</param>
    /// <param name="suppressions">Source of per-sender email suppressions.</param>
    /// <param name="emailSender">Port that delivers the rendered email.</param>
    /// <param name="eventPublisher">Publishes the <c>email.sent</c> and <c>email.failed</c> events.</param>
    /// <param name="config">Configuration source for the public site URL, sender address and signing secret.</param>
    /// <param name="telemetry">Reporter for the email and dead-letter telemetry events.</param>
    /// <param name="logger">Logger for diagnostics (ids only).</param>
    /// <param name="branding">Reads the owner's org name and plan (F-PRF-001).</param>
    /// <param name="features">Provider of the plan's feature toggles (Branding gate).</param>
    /// <param name="tokens">Builds the signer link token.</param>
    /// <param name="templateRoot">Directory that holds the per-kind template folders.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    /// <exception cref="InvalidOperationException">The template is missing.</exception>
    public SendDocumentSignerEmailHandler(
        IDocumentSignerEmailStore store,
        ICollectionEmailStore markers,
        IEmailStore suppressions,
        IEmailSender emailSender,
        IEventPublisher eventPublisher,
        IConfiguration config,
        WaTelemetryReporter telemetry,
        ILogger<SendDocumentSignerEmailHandler> logger,
        ISenderBrandingStore branding,
        IFeaturesProvider features,
        SignerLinkTokens tokens,
        string templateRoot,
        TimeProvider timeProvider)
    {
        _store = store;
        _markers = markers;
        _suppressions = suppressions;
        _emailSender = emailSender;
        _eventPublisher = eventPublisher;
        _config = config;
        _telemetry = telemetry;
        _logger = logger;
        _branding = branding;
        _features = features;
        _tokens = tokens;
        _timeProvider = timeProvider;
        _templates = LoadTemplates(templateRoot);
    }

    /// <summary>Builds the durable marker key: one email per signer turn.</summary>
    /// <param name="recipientId">The signer's recipient row id.</param>
    /// <returns>The JobRun key.</returns>
    public static string NotifiedJobKey(Guid recipientId) => $"document-signer:{recipientId:n}";

    private static (string Html, string Txt) LoadTemplates(string templateRoot)
    {
        var basePath = Path.Combine(templateRoot, Folder);
        var htmlPath = Path.Combine(basePath, "en.html");
        var txtPath = Path.Combine(basePath, "en.txt");
        if (File.Exists(htmlPath) && File.Exists(txtPath))
            return (File.ReadAllText(htmlPath), File.ReadAllText(txtPath));

        throw new InvalidOperationException(
            $"Document email templates for '{Folder}' not found. Expected: {htmlPath} and {txtPath}. " +
            "Verify the workers csproj Content Include for Emails\\templates\\**\\*.");
    }

    /// <inheritdoc />
    public async Task HandleAsync(EventEnvelope envelope, int attempt, int maxDeliveryCount, CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(envelope.Payload);
        using var payloadDoc = JsonDocument.Parse(payloadJson);
        var root = payloadDoc.RootElement;

        if (!root.TryGetProperty("documentId", out var idEl) || idEl.ValueKind != JsonValueKind.String || !idEl.TryGetGuid(out var documentId))
        {
            LogInvalidPayload(_logger, envelope.EventId);
            return;
        }

        var context = await _store.GetAsync(documentId, ct);
        if (context is null)
        {
            LogDocumentMissing(_logger, documentId);
            return;
        }

        // D-40: only a document in flight (Sending or Signed) asks for a signature; Voided, Completed and Draft never do (US-030-04 chain stop). US-030-02: only the signer whose turn it is — none after a decline or once all signed.
        if (!DocumentStatus.IsInFlight(context.Status) || DocumentSigningChain.Current(context.Signers) is not { } next)
            return;
        var signerId = next.Id;
        var to = next.Address;

        var markerKey = NotifiedJobKey(signerId);
        if (await _markers.WasNotifiedAsync(markerKey, ct)) return; // TA-5.2: one email per signer turn

        var suppressed = await _suppressions.GetSuppressedAddressesAsync([to], context.OwnerEmail, ct);
        if (suppressed.Contains(to)) return;

        var secret = _config["Wa:Jwt:Secret"];
        if (string.IsNullOrEmpty(secret))
            throw new InvalidOperationException("Wa:Jwt:Secret is required to build the unsubscribe link."); // retried: the mail needs the link

        var key = Encoding.UTF8.GetBytes(secret);
        var ownerName = context.OwnerDisplayName.Trim();
        if (ownerName.Length == 0) ownerName = context.OwnerEmail.Split('@')[0];
        // US-021-02 D-1: org resolved once at send time; the email is the snapshot. Never logged (TA-9.4).
        var orgName = await SenderBranding.ResolveOrgNameAsync(_branding, _features, context.OwnerAppUserId, ct);
        var senderLine = SenderBranding.ComposeEmailSenderLine(ownerName, orgName);

        var publicOrigin = _config["Wa:Url:Public"] ?? "http://localhost:5173";
        var ctaUrl = $"{publicOrigin}/sign/{context.LinkId}/sign/{_tokens.Create(signerId)}"; // F-SGN-002 US-031-04 URL; the token is never logged
        var subject = $"{SingleLine(senderLine)} asked you to sign {SingleLine(context.Title)}";
        var fromAddress = _config["Wa:Email:FromAddress"] ?? "no-reply@protodrop.com";
        var unsubscribeUrl = $"{publicOrigin}/unsubscribe/{UnsubscribeToken.Create(to, context.OwnerEmail, key)}";
        var htmlBody = Render(_templates.Html, context.Title, senderLine, ctaUrl, unsubscribeUrl, WebUtility.HtmlEncode);
        var textBody = Render(_templates.Txt, context.Title, senderLine, ctaUrl, unsubscribeUrl, s => s);

        try
        {
            await _emailSender.SendAsync(new EmailMessage(to, subject, htmlBody, textBody, fromAddress, null), ct);
        }
        catch (Exception ex)
        {
            LogSendFailed(_logger, ex, documentId, attempt);

            if (attempt == maxDeliveryCount)
            {
                // Final failure (TA-5.1): broker dead-letters after the rethrow — emit the observables first.
                await _eventPublisher.PublishAsync(new EventEnvelope
                {
                    EventId = Guid.NewGuid(),
                    Type = EventType.EmailFailed,
                    Version = 1,
                    OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                    CorrelationId = envelope.CorrelationId,
                    PartitionKey = documentId.ToString("n"),
                    Payload = new { documentId, to, attempt = maxDeliveryCount, reason = ex.GetType().Name, kind = Kind }
                }, ct);
                _telemetry.LogEvent(TelemetryEvents.DlqCount);
                _telemetry.EmailFailures1h();
            }

            throw; // the broker retries (TA-5.1)
        }

        // After the try: a marker or publish failure after a successful send is never reported as a send failure.
        await _markers.MarkNotifiedAsync(markerKey, _timeProvider.GetUtcNow().UtcDateTime, ct);

        await _eventPublisher.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.EmailSent,
            Version = 1,
            OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            CorrelationId = envelope.CorrelationId,
            PartitionKey = documentId.ToString("n"),
            Payload = new { documentId, to, attempt, kind = Kind }
        }, ct);

        _telemetry.LogEvent(TelemetryEvents.EmailSent);
    }

    private static string SingleLine(string s) => string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c));

    private static string Render(string template, string title, string senderName, string ctaUrl, string unsubscribeUrl, Func<string, string> encode)
    {
        var body = template
            .Replace("{{CtaUrl}}", encode(ctaUrl), StringComparison.Ordinal)
            .Replace("{{UnsubscribeUrl}}", encode(unsubscribeUrl), StringComparison.Ordinal);

        // The user's title and name go in last, in one pass, so neither can inject another placeholder.
        return UserPlaceholders().Replace(body, m => encode(m.Groups[1].Value == "DocumentTitle" ? title : senderName));
    }

    [GeneratedRegex(@"\{\{(DocumentTitle|SenderName)\}\}")]
    private static partial Regex UserPlaceholders();

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: invalid document event payload for event {EventId}")]
    private static partial void LogInvalidPayload(ILogger logger, Guid eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: document {DocumentId} not found, signer email skipped")]
    private static partial void LogDocumentMissing(ILogger logger, Guid documentId);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-email: failed to send document signer email for document {DocumentId} attempt {Attempt}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid documentId, int attempt);
}
