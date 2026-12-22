using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-01: f-email handler for <c>album.contributor_invited</c>. Sends the invited person their contributor link.
/// Audience: recipient — no <c>OwnerNotificationGate</c>; an address suppressed for the owner is skipped and the email carries an unsubscribe link.
/// The link token is signed here from the row id; it is never stored. A revoked or expired link, or a closed album, sends nothing.
/// Dedup is a durable JobRun marker per link (see <see cref="NotifiedJobKey"/>) written after a successful send.
/// Logs carry ids only — never the address, the title or the link (TA-9.4).
/// </summary>
public sealed partial class SendAlbumContributorInviteEmailHandler : IEmailEventHandler
{
    /// <summary>Kind written to the <c>email.sent</c> and <c>email.failed</c> payloads.</summary>
    public const string Kind = "album_contributor_invite";

    /// <summary>Template folder under the template root.</summary>
    public const string Folder = "album-contributor-invite";

    private readonly IAlbumInviteEmailStore _store;
    private readonly ICollectionEmailStore _markers;
    private readonly IEmailStore _suppressions;
    private readonly IEmailSender _emailSender;
    private readonly IEventPublisher _eventPublisher;
    private readonly IConfiguration _config;
    private readonly WaTelemetryReporter _telemetry;
    private readonly ILogger<SendAlbumContributorInviteEmailHandler> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly (string Html, string Txt) _templates;

    /// <summary>Initializes a new instance of the <see cref="SendAlbumContributorInviteEmailHandler"/> class and loads the template.</summary>
    /// <param name="store">Reads the link context.</param>
    /// <param name="markers">Keeps the per-link sent marker.</param>
    /// <param name="suppressions">Source of per-sender email suppressions.</param>
    /// <param name="emailSender">Port that delivers the rendered email.</param>
    /// <param name="eventPublisher">Publishes the <c>email.sent</c> and <c>email.failed</c> events.</param>
    /// <param name="config">Configuration source for the public site URL, sender address and signing secret.</param>
    /// <param name="telemetry">Reporter for the email and dead-letter telemetry events.</param>
    /// <param name="logger">Logger for diagnostics (ids only).</param>
    /// <param name="templateRoot">Directory that holds the per-kind template folders.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    /// <exception cref="InvalidOperationException">The template is missing.</exception>
    public SendAlbumContributorInviteEmailHandler(
        IAlbumInviteEmailStore store,
        ICollectionEmailStore markers,
        IEmailStore suppressions,
        IEmailSender emailSender,
        IEventPublisher eventPublisher,
        IConfiguration config,
        WaTelemetryReporter telemetry,
        ILogger<SendAlbumContributorInviteEmailHandler> logger,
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
        _timeProvider = timeProvider;
        _templates = LoadTemplates(templateRoot);
    }

    /// <summary>Builds the durable marker key: one email per link.</summary>
    /// <param name="tokenId">The link row id.</param>
    /// <returns>The JobRun key (57 characters).</returns>
    public static string NotifiedJobKey(Guid tokenId) => $"album-contributor-invite:{tokenId:n}";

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

        if (!TryGetGuid(root, "albumId", out var albumId) || !TryGetGuid(root, "contributorTokenId", out var tokenId)
            || !root.TryGetProperty("to", out var toElement) || toElement.ValueKind != JsonValueKind.String || toElement.GetString() is not { Length: > 0 } to)
        {
            LogInvalidPayload(_logger, envelope.EventId);
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var context = await _store.GetAsync(tokenId, ct);
        if (context is null || context.Revoked || context.ExpiresAtUtc <= now || context.Status == AlbumStatus.Closed)
        {
            LogLinkNotUsable(_logger, tokenId);
            return;
        }

        var markerKey = NotifiedJobKey(tokenId);
        if (await _markers.WasNotifiedAsync(markerKey, ct))
        {
            LogAlreadyNotified(_logger, tokenId);
            return; // TA-5.2: one email per link
        }

        var suppressed = await _suppressions.GetSuppressedAddressesAsync([to], context.OwnerEmail, ct);
        if (suppressed.Count > 0)
            return;

        var secret = _config["Wa:Jwt:Secret"];
        if (string.IsNullOrEmpty(secret))
            throw new InvalidOperationException("Wa:Jwt:Secret is required to build a contributor link."); // retried: the mail is useless without the link

        var key = Encoding.UTF8.GetBytes(secret);
        var publicOrigin = _config["Wa:Url:Public"] ?? "http://localhost:5173";
        var ctaUrl = $"{publicOrigin}/album/{context.LinkId}/contribute/{ContributorLinkToken.Create(tokenId, key)}";
        var unsubscribeUrl = $"{publicOrigin}/unsubscribe/{UnsubscribeToken.Create(to, context.OwnerEmail, key)}";
        var expiresOn = context.ExpiresAtUtc?.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var subject = $"You are invited to add files to {SingleLine(context.AlbumTitle)}";
        var htmlBody = Render(_templates.Html, context.AlbumTitle, expiresOn, ctaUrl, unsubscribeUrl, WebUtility.HtmlEncode);
        var textBody = Render(_templates.Txt, context.AlbumTitle, expiresOn, ctaUrl, unsubscribeUrl, s => s);
        var fromAddress = _config["Wa:Email:FromAddress"] ?? "no-reply@protodrop.com";

        try
        {
            await _emailSender.SendAsync(new EmailMessage(to, subject, htmlBody, textBody, fromAddress, null), ct);
        }
        catch (Exception ex)
        {
            LogSendFailed(_logger, ex, tokenId, attempt);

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
                    PartitionKey = tokenId.ToString("n"),
                    Payload = new { albumId, contributorTokenId = tokenId, to, attempt = maxDeliveryCount, reason = ex.GetType().Name, kind = Kind }
                }, ct);
                _telemetry.LogEvent(TelemetryEvents.DlqCount);
                _telemetry.EmailFailures1h();
            }

            throw;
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
            PartitionKey = tokenId.ToString("n"),
            Payload = new { albumId, contributorTokenId = tokenId, to, attempt, kind = Kind }
        }, ct);

        _telemetry.LogEvent(TelemetryEvents.EmailSent);
    }

    private static bool TryGetGuid(JsonElement root, string name, out Guid value)
    {
        value = Guid.Empty;
        return root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String && el.TryGetGuid(out value);
    }

    private static string SingleLine(string s) => string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c));

    private static string Render(string template, string title, string? expiresOn, string ctaUrl, string unsubscribeUrl, Func<string, string> encode)
    {
        var body = template
            .Replace("{{CtaUrl}}", encode(ctaUrl), StringComparison.Ordinal)
            .Replace("{{UnsubscribeUrl}}", encode(unsubscribeUrl), StringComparison.Ordinal)
            .Replace("{{ExpiresOn}}", encode(expiresOn ?? ""), StringComparison.Ordinal);

        // The user's title goes in last, so it cannot inject another placeholder.
        return TitlePlaceholder().Replace(body, _ => encode(title));
    }

    [GeneratedRegex(@"\{\{AlbumTitle\}\}")]
    private static partial Regex TitlePlaceholder();

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: invalid contributor invite payload for event {EventId}")]
    private static partial void LogInvalidPayload(ILogger logger, Guid eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: contributor link {TokenId} is not usable, invite email skipped")]
    private static partial void LogLinkNotUsable(ILogger logger, Guid tokenId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: contributor link {TokenId} already notified, invite email skipped")]
    private static partial void LogAlreadyNotified(ILogger logger, Guid tokenId);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-email: failed to send contributor invite email for link {TokenId} attempt {Attempt}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid tokenId, int attempt);
}
