using System.Reflection;
using wa.application.Telemetry;
using wa.domain.Telemetry;

namespace wa.application.unit.Telemetry;

// AC-056-4 (T-056-04): an upload_started-style event through WaTelemetryReporter carries the exact TA-10.2 template name and properties — no ad-hoc variants, no renames.
public class WaTelemetryReporterTests
{
    // Same key string as wa.domain.unit's PiiTransforms tests so both projects share one known HMAC vector (TA-9.4).
    private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("Wa:Jwt:Secret test key");

    // ---- Exact template shape (T-056-04 exit check 1 / TA-10.2 line 816) ----

    [Fact]
    public void LogEvent_EmitsExactlyTheClosedSetNameAsTheWholeTemplate_NoOtherProperties()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.LogEvent(TelemetryEvents.UploadStarted); // the upload_started-style event AC-056-4 names

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("upload_started", entry.RenderedText); // template text IS exactly the closed-set name — App Insights queries by it (TA-10.2)
        Assert.Empty(entry.Args); // no properties at all: upload_started has none in TA-10.2, and correlationId/traceparent arrive via FromLogContext enrichment, not here
    }

    [Theory]
    [InlineData(TelemetryEvents.TransferPageViewed)]
    [InlineData(TelemetryEvents.LoginSuccess)]
    public void LogEvent_EachClosedSetEvent_UsesItsExactWireName(string eventName)
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.LogEvent(eventName);

        Assert.Equal(eventName, logger.Entries[0].RenderedText); // no renames: wire value == TA-10.2 literal
        Assert.Empty(logger.Entries[0].Args);
    }

    [Fact]
    public void UploadCompleted_UsesTheOnlyContractNamedProperties_BytesDurationMsRetries()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.UploadCompleted(123456L, 789L, 2); // upload_completed is the only event TA-10.2 names properties for (line 816)

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("upload_completed 123456 bytes in 789 ms after 2 retries", entry.RenderedText); // pins both the exact template text AND argument order — T-056-05 re-asserts this through real Serilog output
        Assert.Equal(new object[] { 123456L, 789L, 2 }, entry.Args); // bytes, durationMs, retries in that order — M.E.L bakes args into FormattedLogValues; extraction below preserves their original order
    }

    // ---- T-014 (TA-4.2#4): transfer_page_viewed carries the linkId hash as its one property (DECISION B) ----

    [Fact]
    public void TransferPageViewed_EmitsExactNameWithLinkIdHashProperty()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.TransferPageViewed("deadbeef"); // the caller passes a PiiTransforms hash — never the raw linkId (TA-9.4 style)

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("transfer_page_viewed deadbeef", entry.RenderedText); // exact template text: the closed-set name + the one {linkId} property (T-014, DECISION B)
        Assert.Equal(new object[] { "deadbeef" }, entry.Args); // the hash is the only property — never the raw 8-char id (TA-9.4 style)
    }

    // ---- US-040-04: upload_started carries the attribution enum ----

    [Fact]
    public void UploadStarted_Org_RendersAttributionOrg()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.UploadStarted(true);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("upload_started org", entry.RenderedText);
        Assert.Equal(new object[] { "org" }, entry.Args);
    }

    [Fact]
    public void UploadStarted_Personal_RendersAttributionPersonal()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.UploadStarted(false);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("upload_started personal", entry.RenderedText);
        Assert.Equal(new object[] { "personal" }, entry.Args);
    }

    // ---- Closed-set gate (EC-056-4: ad-hoc names fail here, not silently later in App Insights) ----

    [Fact]
    public void LogEvent_AdHocName_ThrowsBeforeAnythingIsEmitted()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        Assert.Throws<ArgumentException>(() => reporter.LogEvent("upload_started!")); // a typo must fail fast — "names are code"

        Assert.Empty(logger.Entries); // nothing half-emitted with an ad-hoc name
    }

    [Fact]
    public void LogEvent_MetricName_IsNotAnEvent()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        Assert.Throws<ArgumentException>(() => reporter.LogEvent(TelemetryEvents.UploadSuccessRate)); // metrics share the closed list but are not events (same pipeline, T-056-04 note)
    }

    // ---- TA-9.4 PII slots live on the reporter ----

    [Fact]
    public void FileNameSlot_ReturnsTheSha256Transform_NotTheRawName() =>
        Assert.Equal("18b7cb099a9ea3f50ba899b5ba81e0d377a5f3b16f8f6eeb8b3e58cd4692b993", new WaTelemetryReporter(new RecordingLogger(), Key).FileNameSlot("a.txt")); // raw "a.txt" never enters a property

    [Fact]
    public void StorageBytesActive_TemplateIsNamePlusBytesProperty()
    {
        // T-007-05 / TA-10.2: storage_bytes_active — App Insights queries by the exact template text (AC-007-2's meter half).
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.StorageBytesActive(5_368_709_120L); // exactly STORAGE_QUOTA Free — an account at 5 GB of 5 GB reads a full meter

        var entry = Assert.Single(logger.Entries);
        Assert.StartsWith("storage_bytes_active", entry.RenderedText); // the closed name leads the message text — App Insights queries by it (TA-10.2)
        Assert.Equal("storage_bytes_active 5368709120", entry.RenderedText); // exact template text: the name + the byte count rendered, no other properties (like expiry_job_lag_seconds's {seconds})
        Assert.Equal(new object[] { 5_368_709_120L }, entry.Args); // the byte count is the only property — long-typed, no decimals

        // Closed-set gate: storage_bytes_active stays a metric (same pipeline), not an event.
        Assert.False(TelemetryEvents.IsEvent(TelemetryEvents.StorageBytesActive));
        Assert.Equal(57, TelemetryEvents.AllNames().Count); // closed-set count — matches wa.domain.unit ConstMembers pin (49 events + 8 metrics)
    }

    [Fact]
    public void SignStateViewed_RendersTheWireStateOnly()
    {
        var logger = new RecordingLogger();

        new WaTelemetryReporter(logger, Key).SignStateViewed(wa.domain.SignerPageState.Waiting);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("sign_state_viewed waiting", entry.RenderedText);
        Assert.Equal(new object[] { "waiting" }, entry.Args);
    }

    [Fact]
    public void OrgAuditExport_RendersTheRowCountOnly()
    {
        var logger = new RecordingLogger();

        new WaTelemetryReporter(logger, Key).OrgAuditExport(3);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("org_audit_export 3 rows", entry.RenderedText);
        Assert.Equal(new object[] { 3L }, entry.Args);
    }

    [Fact]
    public void DocumentDeclined_LogsDocumentIdOnly()
    {
        var logger = new RecordingLogger();
        var documentId = Guid.NewGuid();

        new WaTelemetryReporter(logger, Key).DocumentDeclined(documentId);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal($"document_declined {documentId:n}", entry.RenderedText);
        Assert.Equal(new object[] { documentId.ToString("n") }, entry.Args); // no reason, no email
    }

    [Fact]
    public void DocumentFinalGenerated_LogsIdSizeDuration()
    {
        var logger = new RecordingLogger();
        var documentId = Guid.NewGuid();

        new WaTelemetryReporter(logger, Key).DocumentFinalGenerated(documentId, 1234, 56);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal($"document_final_generated {documentId:n} 1234 bytes in 56 ms", entry.RenderedText);
    }

    [Fact]
    public void DocumentVoided_LogsDocumentIdOnly()
    {
        var logger = new RecordingLogger();
        var documentId = Guid.NewGuid();

        new WaTelemetryReporter(logger, Key).DocumentVoided(documentId);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal($"document_voided {documentId:n}", entry.RenderedText);
        Assert.Equal(new object[] { documentId.ToString("n") }, entry.Args);
    }

    [Fact]
    public void SignatureCreated_RendersTheNameDocumentIdAndMethod()
    {
        var logger = new RecordingLogger();
        var documentId = Guid.NewGuid();

        new WaTelemetryReporter(logger, Key).SignatureCreated(documentId, wa.domain.SignMethod.Upload);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal($"signature_created {documentId:n} upload", entry.RenderedText);
        Assert.Equal(new object[] { documentId.ToString("n"), "upload" }, entry.Args);
    }

    [Fact]
    public void AlbumUploaded_RendersTheNameAndItsThreeProperties()
    {
        var logger = new RecordingLogger();

        new WaTelemetryReporter(logger, Key).AlbumUploaded(10, 20, 1);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal("album_uploaded 10 bytes in 20 ms after 1 retries", entry.RenderedText);
        Assert.Equal(new object[] { 10L, 20L, 1 }, entry.Args);
    }

    [Fact]
    public void AlbumUnlockFailed_RendersTheNameAndTheAlbumIdOnly()
    {
        var logger = new RecordingLogger();
        var albumId = Guid.NewGuid();

        new WaTelemetryReporter(logger, Key).AlbumUnlockFailed(albumId);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal($"album_unlock_failed {albumId:n}", entry.RenderedText);
        Assert.Equal(new object[] { albumId.ToString("n") }, entry.Args);
    }

    [Fact]
    public void AlbumOpened_RendersTheNameAlbumIdAndIsMobile()
    {
        var logger = new RecordingLogger();
        var albumId = Guid.NewGuid();

        new WaTelemetryReporter(logger, Key).AlbumOpened(albumId, true);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal($"album_opened {albumId:n} True", entry.RenderedText);
        Assert.Equal(new object[] { albumId.ToString("n"), true }, entry.Args);
    }

    [Fact]
    public void AlbumDownload_RendersTheNameAlbumIdAndPlatform()
    {
        var logger = new RecordingLogger();
        var albumId = Guid.NewGuid();

        new WaTelemetryReporter(logger, Key).AlbumDownload(albumId, "ios");

        var entry = Assert.Single(logger.Entries);
        Assert.Equal($"album_download {albumId:n} ios", entry.RenderedText);
        Assert.Equal(new object[] { albumId.ToString("n"), "ios" }, entry.Args);
    }

    [Fact]
    public void AlbumItemViewed_RendersTheNameAlbumIdAndIsVideo()
    {
        var logger = new RecordingLogger();
        var albumId = Guid.NewGuid();

        new WaTelemetryReporter(logger, Key).AlbumItemViewed(albumId, true);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal($"album_item_viewed {albumId:n} True", entry.RenderedText);
        Assert.Equal(new object[] { albumId.ToString("n"), true }, entry.Args);
    }

    [Fact]
    public void IpSlot_ReturnsTheKeyedHmacTransform_NotTheRawIp() =>
        Assert.Equal("0ee7d12715e0fe81319cd148d4b43302ac231095c09642949a3660c8c664faea", new WaTelemetryReporter(new RecordingLogger(), Key).IpSlot("10.0.0.1")); // keyed by the ctor key — same vector as wa.domain.unit's PiiTransforms tests

    // ---- T-012-05 (EC-012-3 / AC-012-3): file name hashed, no raw name or secret in any property; no silent new raw-string property ----

    [Fact]
    public void FileName_ThroughSlotIntoProperty_EmitsOnlyTheSha256_NeverTheRawName()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.TransferPageViewed(reporter.FileNameSlot("Quarterly Report.pdf")); // the only sanctioned route for a file name into a property (TA-9.4)

        var entry = Assert.Single(logger.Entries);
        var arg = Assert.IsType<string>(Assert.Single(entry.Args));
        Assert.Equal(PiiTransforms.FileName("Quarterly Report.pdf"), arg); // the property IS the SHA-256 transform
        Assert.Matches("^[0-9a-f]{64}$", arg); // 64 lowercase hex chars
        Assert.DoesNotContain("Quarterly", entry.RenderedText); // AC-012-3: no raw name in the rendered event
        Assert.DoesNotContain("Quarterly", arg); // ...nor in any property
    }

    [Fact]
    public void StringParameters_AreAClosedSetOfSlots_NoNewRawStringProperty()
    {
        var actual = typeof(WaTelemetryReporter)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .SelectMany(m => m.GetParameters().Where(p => p.ParameterType == typeof(string)).Select(p => $"{m.Name}.{p.Name}"))
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        // EC-012-3: a new string-typed reporter parameter is a potential raw-PII property. Route PII through FileNameSlot/IpSlot (TA-9.4) and update STRING_SLOT_METHODS in scripts/check-telemetry-pii.mjs. SsoLogin/SsoLoginFailed carry the public org slug and a closed reason set (US-038-02), not PII. AlbumDownload.platform is the closed ios|android|other enum (US-037-03), not PII.
        Assert.Equal(new[] { "AlbumDownload.platform", "FileNameSlot.fileName", "IpSlot.ip", "LogEvent.eventName", "ScimLastSyncAgeSeconds.orgSlug", "ScimSync.orgSlug", "ScimSyncFailed.orgSlug", "ScimSyncFailed.reason", "SsoLogin.orgSlug", "SsoLoginFailed.orgSlug", "SsoLoginFailed.reason", "TransferPageViewed.linkIdHash" }, actual);
    }

    [Fact]
    public void SsoLogin_AndFailure_RenderNameSlugAndReasonOnly()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.SsoLogin("acme");
        reporter.SsoLoginFailed("acme", "not_entitled");

        Assert.Equal(["sso_login acme", "sso_login_failed acme not_entitled"], logger.Entries.Select(e => e.RenderedText));
    }

    [Fact]
    public void ScimSync_RendersSlugAndDuration()
    {
        var logger = new RecordingLogger();
        var reporter = new WaTelemetryReporter(logger, Key);

        reporter.ScimSync("acme", 42);

        Assert.Equal(["scim_sync acme 42"], logger.Entries.Select(e => e.RenderedText));
    }
}
