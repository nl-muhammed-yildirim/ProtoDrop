using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Auth;
using wa.application.UseCases.EmailSettings;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Collections;

/// <summary>
/// CHORE-collector-new-submission-email (F-COL-005, FR-029-7): f-email handler for <c>collection.entry.created</c>. The collection owner gets one calm email per entry.
/// Audience: owner (TA-6.7 #7) — the handler asks <see cref="OwnerNotificationGate"/> before sending, and an address suppressed for the owner
/// (pair owner address / owner address, FR-029-5) is skipped. The email carries an unsubscribe link built on the same pair.
/// Dedup is a durable JobRun marker per entry (see <see cref="NotifiedJobKey"/>) written after a successful send; the in-memory event deduplicator is
/// deliberately not used, because a Service Bus redelivery after a transient failure carries the same event id and would lose the email.
/// Logs carry ids only — never the address, the contributor name or the title (TA-9.4).
/// </summary>
public sealed partial class SendCollectionSubmissionEmailHandler : IEmailEventHandler
{
    /// <summary>Kind written to the <c>email.sent</c> and <c>email.failed</c> payloads.</summary>
    public const string Kind = "collection_new_submission";

    /// <summary>Template folder under the template root.</summary>
    public const string Folder = "collection-new-submission";

    private readonly ICollectionEmailStore _store;
    private readonly IEmailStore _suppressions;
    private readonly OwnerNotificationGate _ownerGate;
    private readonly IEmailSender _emailSender;
    private readonly IEventPublisher _eventPublisher;
    private readonly IConfiguration _config;
    private readonly WaTelemetryReporter _telemetry;
    private readonly ILogger<SendCollectionSubmissionEmailHandler> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly (string Html, string Txt) _templates;

    /// <summary>Initializes a new instance of the <see cref="SendCollectionSubmissionEmailHandler"/> class and loads the template.</summary>
    /// <param name="store">Reads the entry context and keeps the per-entry sent marker.</param>
    /// <param name="suppressions">Source of per-sender email suppressions.</param>
    /// <param name="ownerGate">Owner notification gate (TA-6.7 #7).</param>
    /// <param name="emailSender">Port that delivers the rendered email.</param>
    /// <param name="eventPublisher">Publishes the <c>email.sent</c> and <c>email.failed</c> events.</param>
    /// <param name="config">Configuration source for the public site URL, sender address and signing secret.</param>
    /// <param name="telemetry">Reporter for the email and dead-letter telemetry events.</param>
    /// <param name="logger">Logger for diagnostics (ids only).</param>
    /// <param name="templateRoot">Directory that holds the per-kind template folders.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    /// <exception cref="InvalidOperationException">The template is missing.</exception>
    public SendCollectionSubmissionEmailHandler(
        ICollectionEmailStore store,
        IEmailStore suppressions,
        OwnerNotificationGate ownerGate,
        IEmailSender emailSender,
        IEventPublisher eventPublisher,
        IConfiguration config,
        WaTelemetryReporter telemetry,
        ILogger<SendCollectionSubmissionEmailHandler> logger,
        string templateRoot,
        TimeProvider timeProvider)
    {
        _store = store;
        _suppressions = suppressions;
        _ownerGate = ownerGate;
        _emailSender = emailSender;
        _eventPublisher = eventPublisher;
        _config = config;
        _telemetry = telemetry;
        _logger = logger;
        _timeProvider = timeProvider;
        _templates = LoadTemplates(templateRoot, Folder);
    }

    /// <summary>Builds the durable marker key: one email per entry.</summary>
    /// <param name="entryId">The entry.</param>
    /// <returns>The JobRun key (58 characters).</returns>
    public static string NotifiedJobKey(Guid entryId) => $"collection-new-submission:{entryId:n}";

    private static (string Html, string Txt) LoadTemplates(string templateRoot, string folder)
    {
        var basePath = Path.Combine(templateRoot, folder);
        var htmlPath = Path.Combine(basePath, "en.html");
        var txtPath = Path.Combine(basePath, "en.txt");
        if (File.Exists(htmlPath) && File.Exists(txtPath))
            return (File.ReadAllText(htmlPath), File.ReadAllText(txtPath));

        throw new InvalidOperationException(
            $"Collection email templates for '{folder}' not found. Expected: {htmlPath} and {txtPath}. " +
            "Verify the workers csproj Content Include for Emails\\templates\\**\\*.");
    }

    /// <inheritdoc />
    public async Task HandleAsync(EventEnvelope envelope, int attempt, int maxDeliveryCount, CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(envelope.Payload);
        using var payloadDoc = JsonDocument.Parse(payloadJson);
        var root = payloadDoc.RootElement;

        if (!TryGetGuid(root, "collectionId", out var collectionId) || !TryGetGuid(root, "entryId", out var entryId))
        {
            LogInvalidPayload(_logger, envelope.EventId);
            return;
        }

        var context = await _store.GetSubmissionAsync(collectionId, entryId, ct);
        if (context is null)
        {
            LogEntryNotFound(_logger, entryId);
            return;
        }

        if (string.IsNullOrWhiteSpace(context.OwnerEmail))
            return;

        var markerKey = NotifiedJobKey(entryId);
        if (await _store.WasNotifiedAsync(markerKey, ct))
        {
            LogAlreadyNotified(_logger, entryId);
            return; // TA-5.2: one email per entry
        }

        if (!await _ownerGate.MaySendAsync(context.OwnerAppUserId, ct))
            return; // TA-6.7 #7 (the gate logs the owner id)

        var suppressed = await _suppressions.GetSuppressedAddressesAsync([context.OwnerEmail], context.OwnerEmail, ct);
        if (suppressed.Count > 0)
            return; // FR-029-5/7

        var name = string.IsNullOrWhiteSpace(context.ContributorName) ? null : context.ContributorName.Trim();
        var subject = name is null
            ? $"New submission to {SingleLine(context.CollectionTitle)}"
            : $"New submission to {SingleLine(context.CollectionTitle)} from {SingleLine(name)}";
        var publicOrigin = _config["Wa:Url:Public"] ?? "http://localhost:5173";
        var ctaUrl = $"{publicOrigin}/collections/{collectionId:n}";
        var secret = _config["Wa:Jwt:Secret"];
        var unsubscribeUrl = string.IsNullOrEmpty(secret)
            ? null
            : $"{publicOrigin}/unsubscribe/{UnsubscribeToken.Create(context.OwnerEmail, context.OwnerEmail, Encoding.UTF8.GetBytes(secret))}";
        var htmlBody = Render(_templates.Html, context.CollectionTitle, name, ctaUrl, unsubscribeUrl, WebUtility.HtmlEncode);
        var textBody = Render(_templates.Txt, context.CollectionTitle, name, ctaUrl, unsubscribeUrl, s => s);
        var fromAddress = _config["Wa:Email:FromAddress"] ?? "no-reply@protodrop.com";

        try
        {
            await _emailSender.SendAsync(new EmailMessage(context.OwnerEmail, subject, htmlBody, textBody, fromAddress, null), ct);
        }
        catch (Exception ex)
        {
            LogSendFailed(_logger, ex, entryId, attempt);

            if (attempt == maxDeliveryCount)
            {
                // Final failure (TA-5.1): broker dead-letters after this throw — emit the observables first.
                await _eventPublisher.PublishAsync(new EventEnvelope
                {
                    EventId = Guid.NewGuid(),
                    Type = EventType.EmailFailed,
                    Version = 1,
                    OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                    CorrelationId = envelope.CorrelationId,
                    PartitionKey = entryId.ToString("n"),
                    Payload = new { collectionId, entryId, to = context.OwnerEmail, attempt = maxDeliveryCount, reason = ex.GetType().Name, kind = Kind }
                }, ct);
                _telemetry.LogEvent(TelemetryEvents.DlqCount);
                _telemetry.EmailFailures1h();
            }

            throw;
        }

        // After the try: a marker or publish failure after a successful send is never reported as a send failure.
        await _store.MarkNotifiedAsync(markerKey, _timeProvider.GetUtcNow().UtcDateTime, ct);

        await _eventPublisher.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.EmailSent,
            Version = 1,
            OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            CorrelationId = envelope.CorrelationId,
            PartitionKey = entryId.ToString("n"),
            Payload = new { collectionId, entryId, to = context.OwnerEmail, attempt, kind = Kind }
        }, ct);

        _telemetry.LogEvent(TelemetryEvents.EmailSent);
    }

    private static bool TryGetGuid(JsonElement root, string name, out Guid value)
    {
        value = Guid.Empty;
        return root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String && el.TryGetGuid(out value);
    }

    private static string SingleLine(string s) => string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c));

    private static string Render(string template, string title, string? name, string ctaUrl, string? unsubscribeUrl, Func<string, string> encode)
    {
        var body = Section(Section(template, "Name", name is not null), "Unsubscribe", unsubscribeUrl is not null)
            .Replace("{{CtaUrl}}", encode(ctaUrl), StringComparison.Ordinal)
            .Replace("{{UnsubscribeUrl}}", encode(unsubscribeUrl ?? ""), StringComparison.Ordinal);

        // One pass: neither user string can inject the other placeholder.
        return UserPlaceholders().Replace(body, m => encode(m.Groups[1].Value == "CollectionTitle" ? title : name ?? ""));
    }

    private static string Section(string template, string name, bool keep)
    {
        var open = "{{#" + name + "}}";
        var close = "{{/" + name + "}}";
        var start = template.IndexOf(open, StringComparison.Ordinal);
        var end = template.IndexOf(close, StringComparison.Ordinal);
        if (start < 0 || end < start) return template;
        return keep
            ? template.Remove(end, close.Length).Remove(start, open.Length)
            : template.Remove(start, end + close.Length - start);
    }

    [GeneratedRegex(@"\{\{(CollectionTitle|ContributorName)\}\}")]
    private static partial Regex UserPlaceholders();

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: invalid collection submission payload for event {EventId}")]
    private static partial void LogInvalidPayload(ILogger logger, Guid eventId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: collection entry {EntryId} not found for submission email")]
    private static partial void LogEntryNotFound(ILogger logger, Guid entryId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: entry {EntryId} already notified, submission email skipped")]
    private static partial void LogAlreadyNotified(ILogger logger, Guid entryId);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-email: failed to send collection submission email for entry {EntryId} attempt {Attempt}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid entryId, int attempt);
}
