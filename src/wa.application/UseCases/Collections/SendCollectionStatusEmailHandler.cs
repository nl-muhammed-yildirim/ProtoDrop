using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-029-02 (FR-029-2/5/6, AC-029-1/3/4/5, EC-029-2): f-email handler for <c>collection.entry.status_changed</c>. When the entry moved to a status in
/// <see cref="CollectionStatusEmails"/> (accepted, declined, done) the contributor gets one calm email.
/// US-029-03 (FR-029-3/4, AC-029-2): one email per transition into a reversible status (see <see cref="CollectionStatusEmails.NotifiedJobKey"/>). Recipient audience: governed by per-collector
/// suppression and the unsubscribe link, never by <c>OwnerNotificationGate</c> (TA-6.7 #7).
/// Dedup is a durable JobRun marker written after a successful send — the in-memory event deduplicator is
/// deliberately not used, because a Service Bus redelivery after a transient failure carries the same event id and would lose the email.
/// Nothing is sent, marked, published or logged when the entry has no contributor email. Logs carry ids only (TA-9.4).
/// </summary>
public sealed partial class SendCollectionStatusEmailHandler : IEmailEventHandler
{
    private readonly ICollectionEmailStore _store;
    private readonly IEmailStore _suppressions;
    private readonly IEmailSender _emailSender;
    private readonly IEventPublisher _eventPublisher;
    private readonly IConfiguration _config;
    private readonly WaTelemetryReporter _telemetry;
    private readonly ILogger<SendCollectionStatusEmailHandler> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, (string Html, string Txt)> _templates;

    /// <summary>Initializes a new instance of the <see cref="SendCollectionStatusEmailHandler"/> class and loads the templates of every mapped status.</summary>
    /// <param name="store">Reads the entry context and keeps the per-(entry, status) sent marker.</param>
    /// <param name="suppressions">Source of per-collector email suppressions.</param>
    /// <param name="emailSender">Port that delivers the rendered email.</param>
    /// <param name="eventPublisher">Publishes the <c>email.sent</c> and <c>email.failed</c> events.</param>
    /// <param name="config">Configuration source for the public site URL, sender address and signing secret.</param>
    /// <param name="telemetry">Reporter for the email and dead-letter telemetry events.</param>
    /// <param name="logger">Logger for diagnostics (ids only).</param>
    /// <param name="templateRoot">Directory that holds the per-kind template folders.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    /// <exception cref="InvalidOperationException">A template of a mapped status is missing.</exception>
    public SendCollectionStatusEmailHandler(
        ICollectionEmailStore store,
        IEmailStore suppressions,
        IEmailSender emailSender,
        IEventPublisher eventPublisher,
        IConfiguration config,
        WaTelemetryReporter telemetry,
        ILogger<SendCollectionStatusEmailHandler> logger,
        string templateRoot,
        TimeProvider timeProvider)
    {
        _store = store;
        _suppressions = suppressions;
        _emailSender = emailSender;
        _eventPublisher = eventPublisher;
        _config = config;
        _telemetry = telemetry;
        _logger = logger;
        _timeProvider = timeProvider;
        _templates = CollectionStatusEmails.All.ToDictionary(s => s.Folder, s => LoadTemplates(templateRoot, s.Folder), StringComparer.Ordinal);
    }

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

        var toWire = root.TryGetProperty("to", out var toEl) && toEl.ValueKind == JsonValueKind.String ? toEl.GetString() : null;
        if (!TryGetGuid(root, "collectionId", out var collectionId)
            || !TryGetGuid(root, "entryId", out var entryId)
            || !EntryStatusRules.TryParseTarget(toWire, out var status))
        {
            LogInvalidPayload(_logger, envelope.EventId);
            return;
        }

        if (!CollectionStatusEmails.TryGet(status, out var spec))
            return; // received: no contributor email

        var context = await _store.GetAsync(collectionId, entryId, ct);
        if (context is null)
        {
            LogEntryNotFound(_logger, entryId);
            return;
        }

        if (string.IsNullOrWhiteSpace(context.ContributorEmail))
            return; // AC-029-5: nothing to send, nothing to record

        if (context.Status != status)
        {
            LogStatusMovedOn(_logger, entryId);
            return;
        }

        var markerKey = CollectionStatusEmails.NotifiedJobKey(entryId, status, envelope.EventId);
        if (await _store.WasNotifiedAsync(markerKey, ct))
        {
            LogAlreadyNotified(_logger, entryId);
            return; // AC-029-3
        }

        var suppressed = await _suppressions.GetSuppressedAddressesAsync([context.ContributorEmail], context.OwnerEmail, ct);
        if (suppressed.Count > 0)
            return; // AC-029-4

        var publicOrigin = _config["Wa:Url:Public"] ?? "http://localhost:5173";
        var ctaUrl = $"{publicOrigin}/collect/{context.LinkId}{spec.CtaQuery}";
        var secret = _config["Wa:Jwt:Secret"];
        var unsubscribeUrl = string.IsNullOrEmpty(secret)
            ? null
            : $"{publicOrigin}/unsubscribe/{UnsubscribeToken.Create(context.ContributorEmail, context.OwnerEmail, Encoding.UTF8.GetBytes(secret))}";
        var subject = string.Format(CultureInfo.InvariantCulture, spec.SubjectFormat, context.CollectionTitle);
        var templates = _templates[spec.Folder];
        var htmlBody = Render(templates.Html, context.CollectionTitle, ctaUrl, unsubscribeUrl, WebUtility.HtmlEncode);
        var textBody = Render(templates.Txt, context.CollectionTitle, ctaUrl, unsubscribeUrl, s => s);
        var fromAddress = _config["Wa:Email:FromAddress"] ?? "no-reply@protodrop.com";

        try
        {
            await _emailSender.SendAsync(new EmailMessage(context.ContributorEmail, subject, htmlBody, textBody, fromAddress, null), ct);
        }
        catch (Exception ex)
        {
            LogSendFailed(_logger, ex, entryId, attempt);

            if (attempt == maxDeliveryCount)
            {
                // Final failure (TA-5.1): broker dead-letters after this throw — emit the observables first. Entry status is never touched.
                await _eventPublisher.PublishAsync(new EventEnvelope
                {
                    EventId = Guid.NewGuid(),
                    Type = EventType.EmailFailed,
                    Version = 1,
                    OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                    CorrelationId = envelope.CorrelationId,
                    PartitionKey = entryId.ToString("n"),
                    Payload = new { collectionId, entryId, to = context.ContributorEmail, attempt = maxDeliveryCount, reason = ex.GetType().Name, kind = spec.Kind }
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
            Payload = new { collectionId, entryId, to = context.ContributorEmail, attempt, kind = spec.Kind }
        }, ct);

        _telemetry.LogEvent(TelemetryEvents.EmailSent);
    }

    private static bool TryGetGuid(JsonElement root, string name, out Guid value)
    {
        value = Guid.Empty;
        return root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String && el.TryGetGuid(out value);
    }

    private static string Render(string template, string title, string ctaUrl, string? unsubscribeUrl, Func<string, string> encode)
    {
        var body = Section(template, "Unsubscribe", unsubscribeUrl is not null)
            .Replace("{{CtaUrl}}", encode(ctaUrl), StringComparison.Ordinal)
            .Replace("{{UnsubscribeUrl}}", encode(unsubscribeUrl ?? ""), StringComparison.Ordinal);
        return body.Replace("{{CollectionTitle}}", encode(title), StringComparison.Ordinal); // last: a title cannot inject placeholders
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: invalid collection status payload for event {EventId}")]
    private static partial void LogInvalidPayload(ILogger logger, Guid eventId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: collection entry {EntryId} not found for status email")]
    private static partial void LogEntryNotFound(ILogger logger, Guid entryId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: entry {EntryId} moved on, status email skipped")]
    private static partial void LogStatusMovedOn(ILogger logger, Guid entryId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: entry {EntryId} already notified, status email skipped")]
    private static partial void LogAlreadyNotified(ILogger logger, Guid entryId);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-email: failed to send collection status email for entry {EntryId} attempt {Attempt}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid entryId, int attempt);
}
