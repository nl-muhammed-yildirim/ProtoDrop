using Microsoft.Extensions.Logging;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.Telemetry;

/// <summary>
/// The single telemetry exit (T-056-04 / AC-056-4): every event goes through here so App Insights only ever sees names from the closed TA-10.2 set — no ad-hoc variants, no typos.
/// Template contract (what T-056-05 asserts and what App Insights queries by at T-025 — "names are code"):
/// <list type="bullet">
/// <item>LogEvent(name) → the Serilog template text IS exactly name (e.g. "upload_started"), no properties beyond the log context (correlationId/traceparent land via T-056-01's FromLogContext enrichment — never re-add them).</item>
/// <item>UploadCompleted(...) → "upload_completed {bytes} bytes in {durationMs} ms after {retries} retries" — upload_completed is the only event TA-10.2 names properties for (bytes, durationMs, retries).</item>
/// </list>
/// PII slots (TA-9.4): raw file names and IPs never enter a property untransformed — pass them through <see cref="FileNameSlot"/>/<see cref="IpSlot"/> first.
/// No separate metrics SDK: metrics use the same closed list, emitted by this same pipeline when T-025 needs them (T-056-04 note).
/// </summary>
/// <param name="logger">Logger whose pipeline carries the telemetry events.</param>
/// <param name="hmacKey">Secret key bytes for the IP and User-Agent hashes (UTF-8 of <c>Wa:Jwt:Secret</c>).</param>
public sealed class WaTelemetryReporter(ILogger<WaTelemetryReporter> logger, byte[] hmacKey)
{
    private readonly ILogger<WaTelemetryReporter> _logger = logger;
    private readonly byte[] _hmacKey = hmacKey; // TA-9.4: UTF-8 of Wa:Jwt:Secret, wired in at Program.cs (the reporter stays config-free — the domain transforms take key bytes as parameters)

    /// <summary>Emit a closed-set event with no contract-named properties (the 20 property-free TA-10.2 events — e.g. upload_started, transfer_page_viewed).
    /// Throws <see cref="ArgumentException"/> for anything not in <see cref="TelemetryEvents.IsEvent"/>: ad-hoc names fail fast here, not silently later in App Insights (EC-056-4).</summary>
    /// <param name="eventName">One of the closed TA-10.2 event names from <see cref="TelemetryEvents"/>.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="eventName"/> is not a closed-set event.</exception>
    public void LogEvent(string eventName)
    {
        if (!TelemetryEvents.IsEvent(eventName))
            throw new ArgumentException($"Not a closed TA-10.2 event: '{eventName}'. Add it to TelemetryEvents.cs first (EC-056-4).", nameof(eventName));

        _logger.LogInformation(eventName); // plain-string overload → template text is exactly the event name, nothing else in it
    }

    /// <summary>Emit upload_started with its one PII-safe enum property <c>attribution</c> ("org" | "personal", US-040-04).</summary>
    /// <param name="orgAttributed">True when the draft is attributed to an org workspace.</param>
    public void UploadStarted(bool orgAttributed) =>
        _logger.LogInformation("upload_started {attribution}", TransferAttribution.Of(orgAttributed));

    /// <summary>Emit upload_completed with its three contract-named properties — the only event TA-10.2 names properties for (line 816).</summary>
    /// <param name="bytes">Total bytes uploaded.</param>
    /// <param name="durationMs">Elapsed upload time in milliseconds.</param>
    /// <param name="retries">Number of chunk retries needed.</param>
    public void UploadCompleted(long bytes, long durationMs, int retries) =>
        _logger.LogInformation("upload_completed {bytes} bytes in {durationMs} ms after {retries} retries", bytes, durationMs, retries);

    /// <summary>Emit collection_submitted with its three properties — sizeBytes, durationMs and retries (US-026-01).</summary>
    /// <param name="sizeBytes">Total bytes of the submitted entry.</param>
    /// <param name="durationMs">Elapsed blob-copy time in milliseconds.</param>
    /// <param name="retries">Number of chunk retries the client needed.</param>
    public void CollectionSubmitted(long sizeBytes, long durationMs, int retries) =>
        _logger.LogInformation("collection_submitted {sizeBytes} bytes in {durationMs} ms after {retries} retries", sizeBytes, durationMs, retries);

    /// <summary>Emit album_uploaded with its three properties — sizeBytes, durationMs and retries (US-036-01).</summary>
    /// <param name="sizeBytes">Total bytes of the added files.</param>
    /// <param name="durationMs">Elapsed blob-copy time in milliseconds.</param>
    /// <param name="retries">Number of chunk retries the client needed.</param>
    public void AlbumUploaded(long sizeBytes, long durationMs, int retries) =>
        _logger.LogInformation("album_uploaded {sizeBytes} bytes in {durationMs} ms after {retries} retries", sizeBytes, durationMs, retries);

    /// <summary>Emit zip_generated with its two properties — sizeBytes and durationMs (T-004-01).</summary>
    /// <param name="sizeBytes">Size of the produced zip in bytes.</param>
    /// <param name="durationMs">Time taken to build the zip in milliseconds.</param>
    public void ZipGenerated(long sizeBytes, long durationMs) =>
        _logger.LogInformation("zip_generated {sizeBytes} bytes in {durationMs} ms", sizeBytes, durationMs);

    /// <summary>Emit expiry_job_lag_seconds metric (TA-10.2). Alert P1 at > 1800s (TA-10.3).</summary>
    /// <param name="seconds">How many seconds the expiry job ran behind its schedule.</param>
    public void ExpiryJobLag(long seconds) =>
        _logger.LogInformation("expiry_job_lag_seconds {seconds}", seconds);

    /// <summary>Emit email_failures_1h metric (TA-10.2). Alert P2 at > 50/h (TA-10.3).</summary>
    public void EmailFailures1h() =>
        _logger.LogInformation("email_failures_1h {count}", 1);

    /// <summary>TA-4.2#11 abuse signal: forgot-password request volume (FR-008-6). TA-9.4: no PII — the counter is just 1.</summary>
    public void ForgotPasswordRequested() =>
        _logger.LogInformation("forgot_password_requested {count}", 1);

    /// <summary>Emit storage_bytes_active metric (TA-10.2): the account's active-bytes read as FR-007-4 counts them, feeding the admin storage meter (F-TRF-011-2).</summary>
    /// <param name="bytes">Active storage in bytes.</param>
    public void StorageBytesActive(long bytes) =>
        _logger.LogInformation("storage_bytes_active {bytes}", bytes);

    /// <summary>Emit transfer_page_viewed with its one property — the linkId hash (TA-9.4 style: never the raw 8-char id in telemetry; T-003-01). Template text keeps the exact TA-10.2 name first — App Insights queries by it.</summary>
    /// <param name="linkIdHash">Hash of the transfer link id; never the raw id.</param>
    public void TransferPageViewed(string linkIdHash) =>
        _logger.LogInformation("transfer_page_viewed {linkId}", linkIdHash);

    /// <summary>Emit album_unlock_failed (US-034-02) with its one property, the internal album row id (not a link capability, not PII).</summary>
    /// <param name="albumId">Row id of the album whose password was wrong.</param>
    public void AlbumUnlockFailed(Guid albumId) =>
        _logger.LogInformation("album_unlock_failed {albumId}", albumId.ToString("n"));

    /// <summary>Emit album_item_viewed (US-036-03): an album item was opened; the internal album row id and whether the item is a video (neither is PII).</summary>
    /// <param name="albumId">Row id of the album.</param>
    /// <param name="isVideo">True when the item's stored content type is video.</param>
    public void AlbumItemViewed(Guid albumId, bool isVideo) =>
        _logger.LogInformation("album_item_viewed {albumId} {isVideo}", albumId.ToString("n"), isVideo);

    /// <summary>Emit album_opened (US-037-01): a guest opened an album that is not gated; the internal album row id and whether the client reported a phone viewport (neither is PII).</summary>
    /// <param name="albumId">Row id of the album.</param>
    /// <param name="isMobile">True when the client sent the phone-viewport flag.</param>
    public void AlbumOpened(Guid albumId, bool isMobile) =>
        _logger.LogInformation("album_opened {albumId} {isMobile}", albumId.ToString("n"), isMobile);

    /// <summary>Emit album_download (US-037-03): a guest tapped Download; the internal album row id and the coarse platform ios, android or other (neither is PII).</summary>
    /// <param name="albumId">Row id of the album.</param>
    /// <param name="platform">The normalized platform: ios, android or other.</param>
    public void AlbumDownload(Guid albumId, string platform) =>
        _logger.LogInformation("album_download {albumId} {platform}", albumId.ToString("n"), platform);

    /// <summary>Emit sign_state_viewed (US-031-04): a signer opened their link; only the resolved state, never an identity.</summary>
    /// <param name="state">The state the signer page showed.</param>
    public void SignStateViewed(SignerPageState state) =>
        _logger.LogInformation("sign_state_viewed {state}", SignerPageStates.WireName(state));

    /// <summary>Emit signature_created (US-031-01): a signer signed; the internal document id and the method (draw, type or upload), neither is PII.</summary>
    /// <param name="documentId">Row id of the document.</param>
    /// <param name="method">The stored <see cref="SignMethod"/> byte.</param>
    public void SignatureCreated(Guid documentId, byte method) =>
        _logger.LogInformation("signature_created {documentId} {method}", documentId.ToString("n"), SignMethod.WireName(method));

    /// <summary>Emit document_declined (US-031-03): a signer declined; the internal document id only, never the reason (TA-9.4).</summary>
    /// <param name="documentId">Row id of the document.</param>
    public void DocumentDeclined(Guid documentId) =>
        _logger.LogInformation("document_declined {documentId}", documentId.ToString("n"));

    /// <summary>Emit document_voided (US-030-04): the owner voided a document; the internal document id only (TA-9.4).</summary>
    /// <param name="documentId">Row id of the document.</param>
    public void DocumentVoided(Guid documentId) =>
        _logger.LogInformation("document_voided {documentId}", documentId.ToString("n"));
    /// <summary>US-033-01: the final PDF of a document was written (TA-10.2 <c>document_final_generated</c>).</summary>
    public void DocumentFinalGenerated(Guid documentId, long sizeBytes, long durationMs) =>
        _logger.LogInformation("document_final_generated {documentId} {sizeBytes} bytes in {durationMs} ms", documentId.ToString("n"), sizeBytes, durationMs);

    /// <summary>US-040-03: an org admin exported the audit log (TA-10.2 <c>org_audit_export</c>); the row count only, never an address or filter value.</summary>
    /// <param name="rows">Number of rows in the export.</param>
    public void OrgAuditExport(long rows) => _logger.LogInformation("org_audit_export {count} rows", rows);

    /// <summary>US-038-02: a member signed in through SSO (TA-10.2 <c>sso_login</c>). The slug is an organization identifier, not personal data.</summary>
    /// <param name="orgSlug">Slug from the verified state or link payload, or <c>unknown</c>.</param>
    public void SsoLogin(string orgSlug) => _logger.LogInformation("sso_login {orgSlug}", orgSlug);

    /// <summary>US-038-02: an SSO sign-in failed (TA-10.2 <c>sso_login_failed</c>).</summary>
    /// <param name="orgSlug">Slug from the verified state payload, or <c>unknown</c>.</param>
    /// <param name="reason">One of <c>bad_token | state_mismatch | not_entitled | upstream</c> (<see cref="UseCases.Sso.SsoMemberOutcomeWire.TelemetryReason"/>).</param>
    public void SsoLoginFailed(string orgSlug, string reason) => _logger.LogInformation("sso_login_failed {orgSlug} {reason}", orgSlug, reason);

    /// <summary>US-039-03: a SCIM request failed (TA-10.2 <c>scim_sync_failed</c>). Never the secret, its hash or the header.</summary>
    /// <param name="orgSlug">Slug of the matched organization, or <c>unknown</c>.</param>
    /// <param name="reason">One of <c>unauthorized | bad_body | upstream</c>.</param>
    public void ScimSyncFailed(string orgSlug, string reason) => _logger.LogInformation("scim_sync_failed {orgSlug} {reason}", orgSlug, reason);

    /// <summary>US-039-01: a SCIM write succeeded (TA-10.2 <c>scim_sync</c>).</summary>
    /// <param name="orgSlug">Slug of the organization.</param>
    /// <param name="durationMs">Request duration in milliseconds.</param>
    public void ScimSync(string orgSlug, long durationMs) => _logger.LogInformation("scim_sync {orgSlug} {durationMs}", orgSlug, durationMs);

    /// <summary>US-039-03: seconds since the last successful SCIM sync of an organization (TA-10.2 metric <c>scim.last_sync_age_seconds</c>).</summary>
    /// <param name="orgSlug">Slug of the organization.</param>
    /// <param name="seconds">Age in seconds.</param>
    public void ScimLastSyncAgeSeconds(string orgSlug, long seconds) => _logger.LogInformation("scim.last_sync_age_seconds {orgSlug} {seconds}", orgSlug, seconds);

    // ---- TA-9.4 PII slots — "the reporter's property slots are where those transforms live" ----

    /// <summary>TA-9.4: file name → SHA-256 (deterministic). Call this before putting a file name into an event property.</summary>
    /// <param name="fileName">Raw file name.</param>
    /// <returns>The SHA-256 hex hash that is safe to place in a telemetry property.</returns>
    public string FileNameSlot(string fileName) => PiiTransforms.FileName(fileName);

    /// <summary>TA-9.4: IP → HMAC-SHA256 keyed by Wa:Jwt:Secret bytes. Call this before putting a client IP into an event property (DownloadEvent is the raw-IP exception — TA-10.5).</summary>
    /// <param name="ip">Raw client IP address.</param>
    /// <returns>The keyed HMAC hex hash that is safe to place in a telemetry property.</returns>
    public string IpSlot(string ip) => PiiTransforms.IpAddress(ip, _hmacKey);
}
