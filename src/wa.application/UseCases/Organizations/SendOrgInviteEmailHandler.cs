using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Text;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>
/// US-040-02: f-email handler for <c>org.member.invited</c>. Sends the invitee their join link.
/// Audience: recipient — no <c>OwnerNotificationGate</c>; the invitee may have no account yet. An address suppressed for the inviter is skipped and the email carries an unsubscribe link. The address is read from the invite row, never from the event.
/// A closed or ended invite sends nothing. Dedup is a durable JobRun marker per invite (see <see cref="OrgInvite.EmailMarkerKey"/>) written after a successful send.
/// Logs carry ids only — never the address, the organization name or the link (TA-9.4).
/// </summary>
public sealed partial class SendOrgInviteEmailHandler : IEmailEventHandler
{
    /// <summary>Kind written to the <c>email.sent</c> and <c>email.failed</c> payloads.</summary>
    public const string Kind = "org_invite";

    /// <summary>Template folder under the template root.</summary>
    public const string Folder = "org-invite";

    private readonly IOrgInviteEmailStore _store;
    private readonly ICollectionEmailStore _markers;
    private readonly IEmailStore _suppressions;
    private readonly IEmailSender _emailSender;
    private readonly IEventPublisher _eventPublisher;
    private readonly IConfiguration _config;
    private readonly WaTelemetryReporter _telemetry;
    private readonly ILogger<SendOrgInviteEmailHandler> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly (string Html, string Txt) _templates;

    /// <summary>Initializes a new instance of the <see cref="SendOrgInviteEmailHandler"/> class and loads the template.</summary>
    /// <param name="store">Reads the invite context.</param>
    /// <param name="markers">Keeps the per-invite sent marker.</param>
    /// <param name="suppressions">Source of per-sender email suppressions.</param>
    /// <param name="emailSender">Port that delivers the rendered email.</param>
    /// <param name="eventPublisher">Publishes the <c>email.sent</c> and <c>email.failed</c> events.</param>
    /// <param name="config">Configuration source for the public site URL and sender address.</param>
    /// <param name="telemetry">Reporter for the email and dead-letter telemetry events.</param>
    /// <param name="logger">Logger for diagnostics (ids only).</param>
    /// <param name="templateRoot">Directory that holds the per-kind template folders.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    /// <exception cref="InvalidOperationException">The template is missing.</exception>
    public SendOrgInviteEmailHandler(
        IOrgInviteEmailStore store,
        ICollectionEmailStore markers,
        IEmailStore suppressions,
        IEmailSender emailSender,
        IEventPublisher eventPublisher,
        IConfiguration config,
        WaTelemetryReporter telemetry,
        ILogger<SendOrgInviteEmailHandler> logger,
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

    private static (string Html, string Txt) LoadTemplates(string templateRoot)
    {
        var basePath = Path.Combine(templateRoot, Folder);
        var htmlPath = Path.Combine(basePath, "en.html");
        var txtPath = Path.Combine(basePath, "en.txt");
        if (File.Exists(htmlPath) && File.Exists(txtPath))
            return (File.ReadAllText(htmlPath), File.ReadAllText(txtPath));

        throw new InvalidOperationException(
            $"Org invite email templates for '{Folder}' not found. Expected: {htmlPath} and {txtPath}. " +
            "Verify the workers csproj Content Include for Emails\\templates\\**\\*.");
    }

    /// <inheritdoc />
    public async Task HandleAsync(EventEnvelope envelope, int attempt, int maxDeliveryCount, CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(envelope.Payload);
        using var payloadDoc = JsonDocument.Parse(payloadJson);
        var root = payloadDoc.RootElement;

        if (!TryGetGuid(root, "orgId", out var orgId) || !TryGetGuid(root, "inviteId", out var inviteId)
            || !root.TryGetProperty("token", out var tokenElement) || tokenElement.ValueKind != JsonValueKind.String || tokenElement.GetString() is not { Length: > 0 } token)
        {
            LogInvalidPayload(_logger, envelope.EventId);
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var context = await _store.GetAsync(inviteId, ct);
        if (context is null || context.RedeemedAtUtc is not null || context.ExpiresAtUtc <= now || string.IsNullOrEmpty(context.InviterEmail))
        {
            LogInviteNotUsable(_logger, inviteId);
            return;
        }

        var markerKey = OrgInvite.EmailMarkerKey(inviteId);
        if (await _markers.WasNotifiedAsync(markerKey, ct))
        {
            LogAlreadyNotified(_logger, inviteId);
            return; // TA-5.2: one email per invite
        }

        var to = context.Email;
        var suppressed = await _suppressions.GetSuppressedAddressesAsync([to], context.InviterEmail, ct);
        if (suppressed.Count > 0)
            return;

        var secret = _config["Wa:Jwt:Secret"];
        if (string.IsNullOrEmpty(secret))
            throw new InvalidOperationException("Wa:Jwt:Secret is required to build an unsubscribe link."); // retried: the mail must carry the link

        var key = Encoding.UTF8.GetBytes(secret);
        var publicOrigin = _config["Wa:Url:Public"] ?? "http://localhost:5173";
        var ctaUrl = $"{publicOrigin}/orgs/invite?token={Uri.EscapeDataString(token)}";
        var unsubscribeUrl = $"{publicOrigin}/unsubscribe/{UnsubscribeToken.Create(to, context.InviterEmail, key)}";
        var expiresOn = context.ExpiresAtUtc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var subject = $"You are invited to join {SingleLine(context.OrgName)}";
        var htmlBody = Render(_templates.Html, context.OrgName, expiresOn, ctaUrl, unsubscribeUrl, WebUtility.HtmlEncode);
        var textBody = Render(_templates.Txt, context.OrgName, expiresOn, ctaUrl, unsubscribeUrl, s => s);
        var fromAddress = _config["Wa:Email:FromAddress"] ?? "no-reply@protodrop.com";

        try
        {
            await _emailSender.SendAsync(new EmailMessage(to, subject, htmlBody, textBody, fromAddress, null), ct);
        }
        catch (Exception ex)
        {
            LogSendFailed(_logger, ex, inviteId, attempt);

            if (attempt == maxDeliveryCount)
            {
                // Final failure (TA-5.1): broker dead-letters after this throw - emit the observables first.
                await _eventPublisher.PublishAsync(new EventEnvelope
                {
                    EventId = Guid.NewGuid(),
                    Type = EventType.EmailFailed,
                    Version = 1,
                    OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                    CorrelationId = envelope.CorrelationId,
                    PartitionKey = inviteId.ToString("n"),
                    Payload = new { orgId, inviteId, to, attempt = maxDeliveryCount, reason = ex.GetType().Name, kind = Kind }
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
            PartitionKey = inviteId.ToString("n"),
            Payload = new { orgId, inviteId, to, attempt, kind = Kind }
        }, ct);

        _telemetry.LogEvent(TelemetryEvents.EmailSent);
    }

    private static bool TryGetGuid(JsonElement root, string name, out Guid value)
    {
        value = Guid.Empty;
        return root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String && el.TryGetGuid(out value);
    }

    private static string SingleLine(string s) => string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c));

    private static string Render(string template, string orgName, string expiresOn, string ctaUrl, string unsubscribeUrl, Func<string, string> encode)
    {
        var body = template
            .Replace("{{CtaUrl}}", encode(ctaUrl), StringComparison.Ordinal)
            .Replace("{{UnsubscribeUrl}}", encode(unsubscribeUrl), StringComparison.Ordinal)
            .Replace("{{ExpiresOn}}", encode(expiresOn), StringComparison.Ordinal);

        // The user's organization name goes in last, so it cannot inject another placeholder.
        return body.Replace("{{OrgName}}", encode(orgName), StringComparison.Ordinal);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-email: invalid org invite payload for event {EventId}")]
    private static partial void LogInvalidPayload(ILogger logger, Guid eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: org invite {InviteId} is not usable, invite email skipped")]
    private static partial void LogInviteNotUsable(ILogger logger, Guid inviteId);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-email: org invite {InviteId} already notified, invite email skipped")]
    private static partial void LogAlreadyNotified(ILogger logger, Guid inviteId);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-email: failed to send org invite email for invite {InviteId} attempt {Attempt}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid inviteId, int attempt);
}
