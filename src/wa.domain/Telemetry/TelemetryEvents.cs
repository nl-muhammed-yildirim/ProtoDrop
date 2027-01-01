namespace wa.domain.Telemetry;

/// <summary>
/// The closed TA-10.2 telemetry contract — "names are code" (TA-10.2): exactly these 48 event names + 8 metric names, no others.
/// Adding a member later is an architecture change (EC-056-4: it requires adding the name to TA-10.2 first). No renames — wire values are what App Insights queries by.
/// </summary>
public static class TelemetryEvents
{
    // ---- Events (TA-10.2 line 816) — only upload_completed carries contract-named properties: bytes, durationMs, retries ----

    /// <summary>Event <c>upload_started</c>: a transfer draft was created and the staging upload URLs were issued, before any bytes are uploaded.</summary>
    public const string UploadStarted = "upload_started";
    /// <summary>Event <c>upload_completed</c>: all files of a transfer were uploaded; carries the contract properties bytes, durationMs and retries.</summary>
    public const string UploadCompleted = "upload_completed";
    /// <summary>Event <c>upload_failed</c> (client-emitted): an upload ended in an error and the sender must retry.</summary>
    public const string UploadFailed = "upload_failed";
    /// <summary>Event <c>transfer_page_viewed</c>: a recipient opened a transfer download page.</summary>
    public const string TransferPageViewed = "transfer_page_viewed";
    /// <summary>Event <c>transfer_not_found</c>: a download page was requested for an unknown or deleted link.</summary>
    public const string TransferNotFound = "transfer_not_found";
    /// <summary>Event <c>password_correct</c>: a recipient entered the right password of a protected transfer.</summary>
    public const string PasswordCorrect = "password_correct";
    /// <summary>Event <c>password_wrong</c>: a recipient entered a wrong password of a protected transfer.</summary>
    public const string PasswordWrong = "password_wrong";
    /// <summary>Event <c>download_started</c>: a recipient started downloading a file or the zip.</summary>
    public const string DownloadStarted = "download_started";
    /// <summary>Event <c>download_completed</c> (client-emitted): the recipient's browser was sent to the minted download URL of a file or of the zip (fileId null for the zip); carries fileId, bytes and durationMs. Neither side observes the byte transfer actually finishing.</summary>
    public const string DownloadCompleted = "download_completed";
    /// <summary>Event <c>zip_generated</c>: the zip of a multi-file transfer was built successfully.</summary>
    public const string ZipGenerated = "zip_generated";
    /// <summary>Event <c>zip_failed</c>: building the zip failed.</summary>
    public const string ZipFailed = "zip_failed";
    /// <summary>Event <c>email_sent</c>: a notification email was accepted by the mail provider.</summary>
    public const string EmailSent = "email_sent";
    /// <summary>Event <c>email_failed</c>: sending a notification email failed.</summary>
    public const string EmailFailed = "email_failed";
    /// <summary>Event <c>user_created</c>: a new account was created.</summary>
    public const string UserCreated = "user_created";
    /// <summary>Event <c>login_success</c>: a user signed in successfully.</summary>
    public const string LoginSuccess = "login_success";
    /// <summary>Event <c>login_failed</c>: a sign-in attempt was rejected.</summary>
    public const string LoginFailed = "login_failed";
    /// <summary>Event <c>account_deleted</c>: a user deleted their account.</summary>
    public const string AccountDeleted = "account_deleted";
    /// <summary>Event <c>plan_changed</c>: a user's plan changed (upgrade, downgrade or admin change).</summary>
    public const string PlanChanged = "plan_changed";
    /// <summary>Event <c>translation_missing</c> (client-emitted): the UI asked for an i18n key that has no translation in the active language.</summary>
    public const string TranslationMissing = "translation_missing";
    /// <summary>Event <c>admin_action</c>: an administrator performed an audited action.</summary>
    public const string AdminAction = "admin_action";
    /// <summary>Event <c>dlq_count</c>: an email message exhausted its delivery attempts and is left to dead-letter (TA-5.1).</summary>
    public const string DlqCount = "dlq_count";
    /// <summary>Event <c>email.template_fallback</c>: an email was rendered in the English fallback because the recipient's language has no template.</summary>
    public const string EmailTemplateFallback = "email.template_fallback";
    /// <summary>Event <c>template_render_error</c>: rendering an email template threw.</summary>
    public const string TemplateRenderError = "template_render_error";
    /// <summary>Event <c>branding_logo_missing</c> (US-021-04, EC-021-2): a branded transfer's logo blob could not be found; carries no properties.</summary>
    public const string BrandingLogoMissing = "branding_logo_missing";
    /// <summary>Event <c>ad_impression</c> (US-024-01, F-PRF-004): an ad slot was shown; emitted by the client only, with the property slotId.</summary>
    public const string AdImpression = "ad_impression";
    /// <summary>Event <c>ad_error</c> (US-024-01, F-PRF-004): an ad slot failed to load; emitted by the client only, with the properties slotId and reason.</summary>
    public const string AdError = "ad_error";
    /// <summary>Event <c>collection_created</c> (US-025-01, F-COL-001): a collection was created; server-emitted, carries no properties.</summary>
    public const string CollectionCreated = "collection_created";
    /// <summary>Event <c>collection_submitted</c> (US-026-01, F-COL-002): a contributor's files were stored as a collection entry; server-emitted with sizeBytes, durationMs and retries.</summary>
    public const string CollectionSubmitted = "collection_submitted";
    /// <summary>Event <c>collection_status_changed</c> (US-027-03, F-COL-003; US-028-03, F-COL-004): a submission's status or a collection's own status changed; server-only, carries no properties.</summary>
    public const string CollectionStatusChanged = "collection_status_changed";
    /// <summary>Event <c>album_created</c> (US-034-01, F-ALB-001): a shared album was created; server-only, carries no properties.</summary>
    public const string AlbumCreated = "album_created";
    /// <summary>Event <c>album_unlock_failed</c> (US-034-02, F-ALB-001): a wrong album password was submitted; server-only, carries albumId.</summary>
    public const string AlbumUnlockFailed = "album_unlock_failed";
    /// <summary>Event <c>album_uploaded</c> (US-036-01, F-ALB-003): files were added to an album; server-emitted with sizeBytes, durationMs and retries.</summary>
    public const string AlbumUploaded = "album_uploaded";
    /// <summary>Event <c>album_item_viewed</c> (US-036-03, F-ALB-003): an album item was opened in the lightbox; server-emitted with albumId and isVideo.</summary>
    public const string AlbumItemViewed = "album_item_viewed";
    /// <summary>Event <c>album_shared</c> (US-035-01, F-ALB-002): an owner sent album invites; server-only, carries no properties.</summary>
    public const string AlbumShared = "album_shared";
    /// <summary>Event <c>album_opened</c> (US-037-01, F-ALB-004): a guest opened an album that is not gated; server-emitted with albumId and isMobile.</summary>
    public const string AlbumOpened = "album_opened";
    /// <summary>Event <c>album_download</c> (US-037-03, F-ALB-004): a guest tapped Download on an album item; server-emitted with albumId and platform (ios, android or other).</summary>
    public const string AlbumDownload = "album_download";

    /// <summary>Event <c>document_sent</c> (US-030-01, F-SGN-001): an owner sent a document for signature; server-only, carries no properties.</summary>
    public const string DocumentSent = "document_sent";

    /// <summary>Event <c>sign_state_viewed</c> (US-031-04, F-SGN-002): a signer opened their link; server-emitted with the resolved state only.</summary>
    public const string SignStateViewed = "sign_state_viewed";

    /// <summary>Event <c>signature_created</c> (US-031-01, F-SGN-002): a signer signed; server-emitted with documentId and the method (draw, type or upload).</summary>
    public const string SignatureCreated = "signature_created";

    /// <summary>Event <c>document_declined</c> (US-031-03, F-SGN-002): a signer declined; server-emitted with documentId only, never the reason.</summary>
    public const string DocumentDeclined = "document_declined";

    /// <summary>Event <c>document_voided</c> (US-030-04, F-SGN-001): the owner voided a document; server-emitted with documentId only.</summary>
    public const string DocumentVoided = "document_voided";

    /// <summary>Event <c>document_final_generated</c> (US-033-01, F-SGN-004): the final PDF was written; server-emitted with documentId, sizeBytes and durationMs.</summary>
    public const string DocumentFinalGenerated = "document_final_generated";

    /// <summary>Event <c>org_created</c> (US-040-01, F-ENT-003): an organization was created; server-emitted with no properties.</summary>
    public const string OrgCreated = "org_created";

    /// <summary>Event <c>org_invite_expired</c> (US-040-02, F-ENT-003): the timer closed an expired invite; server-emitted with no properties.</summary>
    public const string OrgInviteExpired = "org_invite_expired";

    /// <summary>Event <c>org_audit_export</c> (US-040-03, F-ENT-003): an admin exported the audit log; server-emitted with the row count only.</summary>
    public const string OrgAuditExport = "org_audit_export";

    /// <summary>Event <c>sso_login</c> (US-038-02, F-ENT-001): a member signed in through SSO; server-emitted with property orgSlug.</summary>
    public const string SsoLogin = "sso_login";

    /// <summary>Event <c>sso_login_failed</c> (US-038-02, F-ENT-001): an SSO sign-in failed; server-emitted with properties orgSlug and reason (closed set).</summary>
    public const string SsoLoginFailed = "sso_login_failed";

    /// <summary>Event <c>scim_sync_failed</c> (US-039-03, F-ENT-002): a SCIM request failed; server-emitted with properties orgSlug and reason (closed set).</summary>
    public const string ScimSyncFailed = "scim_sync_failed";

    /// <summary>Event <c>scim_sync</c> (US-039-01, F-ENT-002): a SCIM write succeeded; server-emitted with properties orgSlug and durationMs.</summary>
    public const string ScimSync = "scim_sync";

    // ---- Metrics (TA-10.2 line 818) — same pipeline, no separate metrics SDK ----

    /// <summary>Metric <c>upload.success_rate</c>: share of successful uploads, evaluated over a 5-minute window.</summary>
    public const string UploadSuccessRate = "upload.success_rate";
    /// <summary>Metric <c>link_to_download_seconds</c>: seconds between a transfer being sent and its first download.</summary>
    public const string LinkToDownloadSeconds = "link_to_download_seconds";
    /// <summary>Metric <c>expiry_job_lag_seconds</c>: how late the expiry job ran relative to its schedule.</summary>
    public const string ExpiryJobLagSeconds = "expiry_job_lag_seconds";
    /// <summary>Metric <c>email_failures_1h</c>: number of failed emails in the last hour.</summary>
    public const string EmailFailures1h = "email_failures_1h";
    /// <summary>Metric <c>active_transfers</c>: number of transfers currently in an active state.</summary>
    public const string ActiveTransfers = "active_transfers";
    /// <summary>Metric <c>storage_bytes_active</c>: total blob bytes held by active transfers.</summary>
    public const string StorageBytesActive = "storage_bytes_active";
    /// <summary>Metric <c>scim.last_sync_age_seconds</c> (US-039-03): seconds since the last successful SCIM sync, per organization with an active secret.</summary>
    public const string ScimLastSyncAgeSeconds = "scim.last_sync_age_seconds";
    /// <summary>Metric <c>api.requests{status}</c>: API request count split by HTTP status; <c>{status}</c> is the wire suffix, not a member.</summary>
    public const string ApiRequestsByStatus = "api.requests{status}";

    private static readonly string[] Events =
    [
        UploadStarted, UploadCompleted, UploadFailed, TransferPageViewed, TransferNotFound, PasswordCorrect, PasswordWrong,
        DownloadStarted, DownloadCompleted, ZipGenerated, ZipFailed, EmailSent, EmailFailed, UserCreated, LoginSuccess,
        LoginFailed, AccountDeleted, PlanChanged, TranslationMissing, AdminAction, DlqCount,
        EmailTemplateFallback, TemplateRenderError, BrandingLogoMissing,
        AdImpression, AdError, CollectionCreated, CollectionSubmitted, CollectionStatusChanged, AlbumCreated, AlbumUnlockFailed, AlbumUploaded, AlbumItemViewed, AlbumShared, AlbumOpened, AlbumDownload, DocumentSent, SignStateViewed, SignatureCreated, DocumentDeclined, DocumentVoided, DocumentFinalGenerated, OrgCreated, OrgInviteExpired, OrgAuditExport, SsoLogin, SsoLoginFailed, ScimSyncFailed, ScimSync
    ];

    private static readonly string[] Metrics =
    [
        UploadSuccessRate, LinkToDownloadSeconds, ExpiryJobLagSeconds, EmailFailures1h, ActiveTransfers, StorageBytesActive, ApiRequestsByStatus, ScimLastSyncAgeSeconds
    ];

    /// <summary>Every closed-set name — events then metrics (56 total). Used by the T-056-04 exit-check test to assert a 1:1 map against the TA-10.2 literals.</summary>
    /// <returns>All event names followed by all metric names, as a new array.</returns>
    public static IReadOnlyList<string> AllNames() => Events.Concat(Metrics).ToArray();

    /// <summary>true iff the name is a closed-set event (not a metric, not an ad-hoc string).</summary>
    /// <param name="name">Telemetry name to test.</param>
    /// <returns><see langword="true"/> when <paramref name="name"/> is one of the closed event names; otherwise <see langword="false"/>.</returns>
    public static bool IsEvent(string name) => Events.Contains(name);
}
