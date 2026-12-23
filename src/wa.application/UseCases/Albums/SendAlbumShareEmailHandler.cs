using System.Net;
using System.Runtime.ExceptionServices;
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

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-035-01: f-email handler for <c>album.invited</c>. Sends one email per invited address with the public album link.
/// Audience: recipient — no <c>OwnerNotificationGate</c>; an address suppressed for the owner is skipped and every email carries an unsubscribe link.
/// Dedup is a durable JobRun marker per address (see <see cref="NotifiedJobKey"/>) written after a successful send, so a redelivery skips what was sent.
/// One failing address does not block the others; the first failure is rethrown after the loop so the broker retries.
/// US-035-03: the From line is the US-021-02 sender line (org name for Pro owners with org branding, the owner name otherwise).
/// Logs carry ids and the address index only — never the address, the title or the owner name (TA-9.4).
/// </summary>
public sealed partial class SendAlbumShareEmailHandler : IEmailEventHandler
{
    /// <summary>Kind written to the <c>email.sent</c> and <c>email.failed</c> payloads.</summary>
    public const string Kind = "album_invite";

    /// <summary>Template folder under the template root.</summary>
    public const string Folder = "album-invite";

    private readonly IAlbumShareEmailStore _store;
    private readonly ICollectionEmailStore _markers;
    private readonly IEmailStore _suppressions;
    private readonly IEmailSender _emailSender;
    private readonly IEventPublisher _eventPublisher;
    private readonly IConfiguration _config;
    private readonly WaTelemetryReporter _telemetry;
    private readonly ILogger<SendAlbumShareEmailHandler> _logger;
    private readonly ISenderBrandingStore _branding;
    private readonly IFeaturesProvider _features;
    private readonly TimeProvider _timeProvider;
    private readonly (string Html, string Txt) _templates;

    /// <summary>Initializes a new instance of the <see cref="SendAlbumShareEmailHandler"/> class and loads the template.</summary>
    /// <param name="store">Reads the album context.</param>
    /// <param name="markers">Keeps the per-address sent marker.</param>
    /// <param name="suppressions">Source of per-sender email suppressions.</param>
    /// <param name="emailSender">Port that delivers the rendered email.</param>
    /// <param name="eventPublisher">Publishes the <c>email.sent</c> and <c>email.failed</c> events.</param>
    /// <param name="config">Configuration source for the public site URL, sender address and signing secret.</param>
    /// <param name="telemetry">Reporter for the email and dead-letter telemetry events.</param>
    /// <param name="logger">Logger for diagnostics (ids only).</param>
    /// <param name="branding">Reads the owner's org name and plan (F-PRF-001).</param>
    /// <param name="features">Provider of the plan's feature toggles (Branding gate).</param>
    /// <param name="templateRoot">Directory that holds the per-kind template folders.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    /// <exception cref="InvalidOperationException">The template is missing.</exception>
    public SendAlbumShareEmailHandler(
        IAlbumShareEmailStore store,
        ICollectionEmailStore markers,
        IEmailStore suppressions,
        IEmailSender emailSender,
        IEventPublisher eventPublisher,
        IConfiguration config,
        WaTelemetryReporter telemetry,
        ILogger<SendAlbumShareEmailHandler> logger,
        ISenderBrandingStore branding,
        IFeaturesProvider features,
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
        _timeProvider = timeProvider;
        _templates = LoadTemplates(templateRoot);
    }

    /// <summary>Builds the durable marker key: one email per address of one send.</summary>
    /// <param name="eventId">The <c>album.invited</c> event id.</param>
    /// <param name="index">Position of the address in the payload (stable across redelivery).</param>
    /// <returns>The JobRun key.</returns>
    public static string NotifiedJobKey(Guid eventId, int index) => $"album-invite:{eventId:n}:{index}";

    private static (string Html, string Txt) LoadTemplates(string templateRoot)
    {
        var basePath = Path.Combine(templateRoot, Folder);
        var htmlPath = Path.Combine(basePath, "en.html");
        var txtPath = Path.Combine(basePath, "en.txt");
        if (File.Exists(htmlPath) && File.Exists(txtPath))
            return (File.ReadAllText(htmlPath), File.ReadAllText(txtPath));

        throw new InvalidOperationException(
            $"Album email templates for '{Folder}' not found. Expected: {htmlPath} and {txtPath}. " +
            "Verify the workers csproj Content Include for Emails\\templates\\**\\*.");
    }

    /// <inheritdoc />
    public async Task HandleAsync(EventEnvelope envelope, int attempt, int maxDeliveryCount, CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(envelope.Payload);
        using var payloadDoc = JsonDocument.Parse(payloadJson);
        var root = payloadDoc.RootElement;

        if (!TryGetGuid(root, "albumId", out var albumId) || !TryGetEmails(root, out var emails))
        {
            LogInvalidPayload(_logger, envelope.EventId);
            return;
        }

        var context = await _store.GetAsync(albumId, ct);
        if (context is null)
        {
            LogAlbumMissing(_logger, albumId);
            return; // no status check: a closed album still shows on its link (D9)
        }

        var secret = _config["Wa:Jwt:Secret"];
        if (string.IsNullOrEmpty(secret))
            throw new InvalidOperationException("Wa:Jwt:Secret is required to build the unsubscribe link."); // retried: the mail needs the link

        var key = Encoding.UTF8.GetBytes(secret);
        var suppressed = await _suppressions.GetSuppressedAddressesAsync(emails, context.OwnerEmail, ct);
        var ownerName = context.OwnerDisplayName.Trim();
        if (ownerName.Length == 0) ownerName = context.OwnerEmail.Split('@')[0];
        // US-035-03 (FR-035-3, US-021-02 D-1): org resolved once at send time; the email is the snapshot. Never logged (TA-9.4).
        var orgName = await SenderBranding.ResolveOrgNameAsync(_branding, _features, context.OwnerAppUserId, ct);
        var senderLine = SenderBranding.ComposeEmailSenderLine(ownerName, orgName);

        var publicOrigin = _config["Wa:Url:Public"] ?? "http://localhost:5173";
        var ctaUrl = $"{publicOrigin}/album/{context.LinkId}";
        var subject = $"You're invited to {SingleLine(context.AlbumTitle)}";
        var fromAddress = _config["Wa:Email:FromAddress"] ?? "no-reply@protodrop.com";

        Exception? first = null;
        for (var i = 0; i < emails.Count; i++)
        {
            var to = emails[i];
            if (suppressed.Contains(to)) continue;

            var markerKey = NotifiedJobKey(envelope.EventId, i);
            if (await _markers.WasNotifiedAsync(markerKey, ct)) continue; // TA-5.2: one email per address per send

            var unsubscribeUrl = $"{publicOrigin}/unsubscribe/{UnsubscribeToken.Create(to, context.OwnerEmail, key)}";
            var htmlBody = Render(_templates.Html, context.AlbumTitle, senderLine, ctaUrl, unsubscribeUrl, WebUtility.HtmlEncode);
            var textBody = Render(_templates.Txt, context.AlbumTitle, senderLine, ctaUrl, unsubscribeUrl, s => s);

            try
            {
                await _emailSender.SendAsync(new EmailMessage(to, subject, htmlBody, textBody, fromAddress, null), ct);
            }
            catch (Exception ex)
            {
                LogSendFailed(_logger, ex, albumId, i, attempt);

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
                        PartitionKey = albumId.ToString("n"),
                        Payload = new { albumId, to, attempt = maxDeliveryCount, reason = ex.GetType().Name, kind = Kind }
                    }, ct);
                    _telemetry.LogEvent(TelemetryEvents.DlqCount);
                    _telemetry.EmailFailures1h();
                }

                first ??= ex;
                continue;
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
                PartitionKey = albumId.ToString("n"),
                Payload = new { albumId, to, attempt, kind = Kind }
            }, ct);

            _telemetry.LogEvent(TelemetryEvents.EmailSent);
        }

        if (first is not null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    private static bool TryGetGuid(JsonElement root, string name, out Guid value)
    {
        value = Guid.Empty;
        return root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String && el.TryGetGuid(out value);
    }

    private static bool TryGetEmails(JsonElement root, out List<string> emails)
    {
        emails = [];
        if (!root.TryGetProperty("emails", out var arr) || arr.ValueKind != JsonValueKind.Array) return false;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 } s) return false;
            emails.Add(s);
        }

        return emails.Count > 0;
    }

    private static string SingleLine(string s) => string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c));

    private static string Render(string template, string title, string ownerName, string ctaUrl, string unsubscribeUrl, Func<string, string> encode)
    {
        var body = template
            .Replace("{{CtaUrl}}", encode(ctaUrl), StringComparison.Ordinal)
            .Replace("{{UnsubscribeUrl}}", encode(unsubscribeUrl), StringComparison.Ordinal);

        // The user's title and name go in last, in one pass, so neither can inject another placeholder.
        return UserPlaceholders().Replace(body, m => encode(m.Groups[1].Value == "AlbumTitle" ? title : ownerName));
    }

    [GeneratedRegex(@"\{\{(AlbumTitle|OwnerName)\}\}")]
    private static partial Regex UserPlaceholders();

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: invalid album invite payload for event {EventId}")]
    private static partial void LogInvalidPayload(ILogger logger, Guid eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: album {AlbumId} not found, invite emails skipped")]
    private static partial void LogAlbumMissing(ILogger logger, Guid albumId);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-email: failed to send album invite email for album {AlbumId} address #{Index} attempt {Attempt}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid albumId, int index, int attempt);
}
