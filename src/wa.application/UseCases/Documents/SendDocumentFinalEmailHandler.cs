using System.Net;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Collections;
using wa.application.UseCases.EmailSettings;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-033-02 (FR-033-3, AC-033-2, D-40): f-email handler for <c>document.completed</c>. Sends one <c>final_ready</c> email to the sender and to every signer who signed,
/// each with a personal link to the download page. The sender goes through <see cref="OwnerNotificationGate"/> (TA-6.7 #7); signers are recipient audience.
/// Dedup is a durable JobRun marker per party written after a successful send (see <see cref="OwnerJobKey"/>, <see cref="SignerJobKey"/>), so a replay sends nothing twice.
/// A failed party never blocks the others: the first failure is rethrown after the loop so the broker retries, and sent parties are skipped by their markers.
/// Logs carry ids only — never an address or the title (TA-9.4).
/// </summary>
public sealed partial class SendDocumentFinalEmailHandler : IEmailEventHandler
{
    /// <summary>Kind written to the <c>email.sent</c> and <c>email.failed</c> payloads.</summary>
    public const string Kind = "final_ready";

    /// <summary>Template folder under the template root.</summary>
    public const string Folder = "document-final-ready";

    private readonly IDocumentSignerEmailStore _store;
    private readonly ICollectionEmailStore _markers;
    private readonly IEmailStore _suppressions;
    private readonly OwnerNotificationGate _ownerGate;
    private readonly IEmailSender _emailSender;
    private readonly IEventPublisher _eventPublisher;
    private readonly IConfiguration _config;
    private readonly WaTelemetryReporter _telemetry;
    private readonly ILogger<SendDocumentFinalEmailHandler> _logger;
    private readonly SignerLinkTokens _tokens;
    private readonly TimeProvider _timeProvider;
    private readonly (string Html, string Txt) _templates;

    /// <summary>Initializes a new instance of the <see cref="SendDocumentFinalEmailHandler"/> class and loads the template.</summary>
    /// <param name="store">Reads the document context.</param>
    /// <param name="markers">Keeps the per-party sent marker.</param>
    /// <param name="suppressions">Source of per-sender email suppressions.</param>
    /// <param name="ownerGate">Owner notification gate (TA-6.7 #7); applies to the sender only.</param>
    /// <param name="emailSender">Port that delivers the rendered email.</param>
    /// <param name="eventPublisher">Publishes the <c>email.sent</c> and <c>email.failed</c> events.</param>
    /// <param name="config">Configuration source for the public site URL, sender address and signing secret.</param>
    /// <param name="telemetry">Reporter for the email and dead-letter telemetry events.</param>
    /// <param name="logger">Logger for diagnostics (ids only).</param>
    /// <param name="tokens">Builds the personal final-document token.</param>
    /// <param name="templateRoot">Directory that holds the per-kind template folders.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    /// <exception cref="InvalidOperationException">The template is missing.</exception>
    public SendDocumentFinalEmailHandler(
        IDocumentSignerEmailStore store,
        ICollectionEmailStore markers,
        IEmailStore suppressions,
        OwnerNotificationGate ownerGate,
        IEmailSender emailSender,
        IEventPublisher eventPublisher,
        IConfiguration config,
        WaTelemetryReporter telemetry,
        ILogger<SendDocumentFinalEmailHandler> logger,
        SignerLinkTokens tokens,
        string templateRoot,
        TimeProvider timeProvider)
    {
        _store = store;
        _markers = markers;
        _suppressions = suppressions;
        _ownerGate = ownerGate;
        _emailSender = emailSender;
        _eventPublisher = eventPublisher;
        _config = config;
        _telemetry = telemetry;
        _logger = logger;
        _tokens = tokens;
        _timeProvider = timeProvider;
        _templates = LoadTemplates(templateRoot);
    }

    /// <summary>Builds the durable marker key of the sender's final email: one per document.</summary>
    /// <param name="documentId">The document.</param>
    /// <returns>The JobRun key.</returns>
    public static string OwnerJobKey(Guid documentId) => $"document-final-owner:{documentId:n}";

    /// <summary>Builds the durable marker key of one signer's final email: one per recipient row, which belongs to one document.</summary>
    /// <param name="recipientId">The signer's recipient row id.</param>
    /// <returns>The JobRun key.</returns>
    public static string SignerJobKey(Guid recipientId) => $"document-final:{recipientId:n}";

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

        if (context.Status != DocumentStatus.Completed) return;

        var signed = context.Signers.Where(s => s.Status == DocumentRecipientStatus.Signed).OrderBy(s => s.Order).ToList();
        var parties = new List<(Guid PartyId, string Address, string MarkerKey, bool IsOwner)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(context.OwnerEmail) && seen.Add(context.OwnerEmail))
            parties.Add((context.OwnerAppUserId, context.OwnerEmail, OwnerJobKey(documentId), true));
        foreach (var s in signed)
            if (seen.Add(s.Address))
                parties.Add((s.Id, s.Address, SignerJobKey(s.Id), false));

        var secret = _config["Wa:Jwt:Secret"];
        if (string.IsNullOrEmpty(secret))
            throw new InvalidOperationException("Wa:Jwt:Secret is required to build the personal link and the unsubscribe link."); // retried: the mail needs the links

        var key = Encoding.UTF8.GetBytes(secret);
        var suppressed = await _suppressions.GetSuppressedAddressesAsync([.. parties.Select(p => p.Address)], context.OwnerEmail, ct);
        var publicOrigin = _config["Wa:Url:Public"] ?? "http://localhost:5173";
        var fromAddress = _config["Wa:Email:FromAddress"] ?? "no-reply@protodrop.com";
        var subject = $"Your signed document {SingleLine(context.Title)} is ready";
        var signerList = BuildSignerLines(signed);
        var signerHtml = string.Concat(signerList.Select(l => $"<li style=\"margin: 0 0 4px 0;\">{WebUtility.HtmlEncode(l)}</li>"));
        var signerText = string.Concat(signerList.Select(l => $"- {l}\n"));

        ExceptionDispatchInfo? firstFailure = null;
        foreach (var party in parties)
        {
            if (await _markers.WasNotifiedAsync(party.MarkerKey, ct)) continue; // TA-5.2: one email per party
            if (party.IsOwner && !await _ownerGate.MaySendAsync(context.OwnerAppUserId, ct)) continue; // TA-6.7 #7 (the gate logs the owner id)
            if (suppressed.Contains(party.Address)) continue;

            var ctaUrl = $"{publicOrigin}/sign/{context.LinkId}/final/{_tokens.CreateFinal(documentId, party.PartyId)}"; // the token is never logged
            var unsubscribeUrl = $"{publicOrigin}/unsubscribe/{UnsubscribeToken.Create(party.Address, context.OwnerEmail, key)}";
            var htmlBody = Render(_templates.Html, context.Title, signerHtml, ctaUrl, unsubscribeUrl, WebUtility.HtmlEncode);
            var textBody = Render(_templates.Txt, context.Title, signerText, ctaUrl, unsubscribeUrl, s => s);

            try
            {
                await _emailSender.SendAsync(new EmailMessage(party.Address, subject, htmlBody, textBody, fromAddress, null), ct);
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
                        Payload = new { documentId, to = party.Address, attempt = maxDeliveryCount, reason = ex.GetType().Name, kind = Kind }
                    }, ct);
                    _telemetry.LogEvent(TelemetryEvents.DlqCount);
                    _telemetry.EmailFailures1h();
                }

                firstFailure ??= ExceptionDispatchInfo.Capture(ex);
                continue; // the other parties still get theirs
            }

            // After the try: a marker or publish failure after a successful send is never reported as a send failure.
            await _markers.MarkNotifiedAsync(party.MarkerKey, _timeProvider.GetUtcNow().UtcDateTime, ct);

            await _eventPublisher.PublishAsync(new EventEnvelope
            {
                EventId = Guid.NewGuid(),
                Type = EventType.EmailSent,
                Version = 1,
                OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                CorrelationId = envelope.CorrelationId,
                PartitionKey = documentId.ToString("n"),
                Payload = new { documentId, to = party.Address, attempt, kind = Kind }
            }, ct);

            _telemetry.LogEvent(TelemetryEvents.EmailSent);
        }

        firstFailure?.Throw(); // the broker retries (TA-5.1); parties already sent are skipped by their markers
    }

    private static List<string> BuildSignerLines(List<DocumentRecipient> signed)
        => [.. signed.Select(s => s.SignedAtUtc is { } at ? $"{SingleLine(s.Address)} — {FinalDocumentLayout.FormatStamp(at)}" : SingleLine(s.Address))];

    private static string SingleLine(string s) => string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c));

    private static string Render(string template, string title, string signerList, string ctaUrl, string unsubscribeUrl, Func<string, string> encode)
    {
        var body = template
            .Replace("{{CtaUrl}}", encode(ctaUrl), StringComparison.Ordinal)
            .Replace("{{UnsubscribeUrl}}", encode(unsubscribeUrl), StringComparison.Ordinal);

        // The user's title and the signer list go in last, in one pass, so neither can inject another placeholder.
        // The list is already encoded for its format; only the title passes through encode.
        return UserPlaceholders().Replace(body, m => m.Groups[1].Value == "DocumentTitle" ? encode(title) : signerList);
    }

    [GeneratedRegex(@"\{\{(DocumentTitle|SignerList)\}\}")]
    private static partial Regex UserPlaceholders();

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: invalid document event payload for event {EventId}")]
    private static partial void LogInvalidPayload(ILogger logger, Guid eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: document {DocumentId} not found, final email skipped")]
    private static partial void LogDocumentMissing(ILogger logger, Guid documentId);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-email: failed to send document final email for document {DocumentId} attempt {Attempt}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid documentId, int attempt);
}
