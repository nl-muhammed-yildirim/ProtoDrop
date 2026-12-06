using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.unit.Transfers;

// T-014 (TA-4.2#4): the handler is the only business logic behind GET /api/v1/public/transfers/{linkId} (TA-4.2a).
// Active → full metadata payload (no SAS minted, no download consumed); terminal states → minimal result, no file rows.
public class GetPublicTransferHandlerTests
{
    private readonly StubPublicTransferStore _store;
    private readonly TelemetryRecorder _telemetryLogger;
    private readonly StubUnlockTokenMinter _minter;
    private readonly StubSenderBrandingStore _branding = new();
    private readonly StubLogoBlobs _blobs = new();
    private readonly StubUserPlanStore _users = new();
    private readonly StubFlagResolver _flags = new();
    private GetPublicTransferHandler _handler;

    public GetPublicTransferHandlerTests()
    {
        _store = new StubPublicTransferStore();
        _telemetryLogger = new TelemetryRecorder();
        _minter = new StubUnlockTokenMinter();
        _handler = CreateHandler(maxZipSize: 4294967296, maxDownloads: 100); // free-plan seeded values (TA-3.4: no literals in handler code — the stub is test data)
    }

    private GetPublicTransferHandler CreateHandler(long maxZipSize, int maxDownloads, IUnlockTokenMinter? tokens = null) => new(
        _store,
        NewLimits(maxZipSize, maxDownloads),
        new WaTelemetryReporter(_telemetryLogger, System.Text.Encoding.UTF8.GetBytes("unit-test-key")),
        tokens ?? _minter,
        _branding,
        new StubFeaturesProvider(),
        _blobs,
        new StubLogoMinter(),
        _users,
        _flags,
        NullLogger<GetPublicTransferHandler>.Instance);

    // ---- Active: full metadata payload (exit check 3 / FR-003-5) ----

    [Fact]
    public async Task Handle_Active_FiniteCap_ReturnsFullView()
    {
        var firstFile = new PublicFileItem(Guid.NewGuid(), "a.txt", 100);
        var secondFile = new PublicFileItem(Guid.NewGuid(), "b.txt", 200);
        _store.SetupActive(files: [firstFile, secondFile], maxDownloads: 100, downloadsCount: 13, passwordHash: null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.Equal("Alice", result.From); // SenderName pass-through
        Assert.Equal("Hello there", result.Note);
        Assert.Equal([firstFile, secondFile], result.Files!.ToArray()); // file rows pass through in store order (adapter orders by SortOrder)
        // FileCount=2 and TotalBytes=300 ≤ MaxZipSize → true — the test comment was wrong, but the logic is correct
        Assert.True(result.HasDownloadAll); // FileCount ≥ 2 AND TotalBytes ≤ MaxZipSize
        Assert.Equal(87, result.DownloadsLeft); // 100 - 13 — same MaxDownloads/DownloadsCount columns TA-7.2's flip uses
        Assert.False(result.PasswordRequired);
    }

    [Fact]
    public async Task Handle_Active_UnlimitedCap_DownloadsLeftNull()
    {
        // T-007-01: The handler now uses limits.IsMaxDownloadsInfinite() instead of transfer.MaxDownloads == -1.
        // We need to set up the limits provider with MaxDownloads = -1 (infinite) for this test.
        _handler = CreateHandler(maxZipSize: 4294967296, maxDownloads: -1); // Business plan (∞) — MaxDownloads=-1 → IsMaxDownloadsInfinite() true

        _store.SetupActive(files: [], maxDownloads: -1, downloadsCount: 0, passwordHash: null); // MaxDownloads=-1 → Business (∞)

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.Null(result.DownloadsLeft); // FR-003-5: "Downloads left" hidden for infinite caps — JSON null on the wire (T-007-01 helper)
        Assert.False(result.PasswordRequired);
    }

    [Fact]
    public async Task Handle_Active_HasDownloadAll_FalseWhenSingleFile()
    {
        _store.SetupActive(files: [new PublicFileItem(Guid.NewGuid(), "a.txt", 100)], maxDownloads: 1, downloadsCount: 0, passwordHash: null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.False(result.HasDownloadAll); // <2 files → false even under the zip limit
    }

    [Fact]
    public async Task Handle_Active_HasDownloadAll_FalseWhenTotalExceedsMaxZipSize()
    {
        _store.SetupActive(
            files: [new PublicFileItem(Guid.NewGuid(), "a.txt", 2500000000), new PublicFileItem(Guid.NewGuid(), "b.txt", 2500000000)],
            maxDownloads: 1, downloadsCount: 0, passwordHash: null); // 5 GB > the stub's MaxZipSize (4294967296)

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.False(result.HasDownloadAll); // total > MAX_ZIP_SIZE via ILimitsProvider — no literal in the handler
    }

    [Fact]
    public async Task Handle_Active_HasDownloadAll_TrueWhenTwoFilesUnderZipLimit()
    {
        _store.SetupActive(
            files: [new PublicFileItem(Guid.NewGuid(), "a.txt", 100), new PublicFileItem(Guid.NewGuid(), "b.txt", 200)],
            maxDownloads: 1, downloadsCount: 0, passwordHash: null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.True(result.HasDownloadAll); // ≥2 files AND total ≤ MaxZipSize
    }

    [Fact]
    public async Task Handle_Active_HasDownloadAll_TrueWhenTotalEqualsMaxZipSize()
    {
        _store.SetupActive(
            files: [new PublicFileItem(Guid.NewGuid(), "a.txt", 2147483648), new PublicFileItem(Guid.NewGuid(), "b.txt", 2147483648)],
            maxDownloads: 1, downloadsCount: 0, passwordHash: null); // sum == the stub's MaxZipSize (4294967296)

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.True(result.HasDownloadAll); // cap is "exceeds", not "equals" (US-004-03 alt flow)
    }

    // ---- Terminal states: minimal result, no file rows (AC-003-3, no byte leak) ----

    [Fact]
    public async Task Handle_Expired_ReturnsExpired_NoFiles_SenderEmailPassedThrough()
    {
        _store.SetupStatus(status: 2, senderEmail: "alice@example.com");

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Expired, result.State);
        Assert.Null(result.Files); // no file list on the wire (AC-003-3)
        Assert.Null(result.From);
        Assert.Null(result.Note);
        Assert.Null(result.DownloadsLeft);
        Assert.False(result.HasDownloadAll);
        Assert.Equal("alice@example.com", result.SenderEmail); // endpoint renders it into Problem+JSON details
    }

    [Fact]
    public async Task Handle_DownloadLimit_ReturnsDownloadLimit_NoFiles()
    {
        _store.SetupStatus(status: 3, senderEmail: null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.DownloadLimit, result.State);
        Assert.Null(result.Files);
        Assert.Null(result.SenderEmail);
    }

    [Fact]
    public async Task Handle_UnknownLinkId_ReturnsNotFound_SenderEmailNull()
    {
        _store.Transfer = null; // no row

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.NotFound, result.State);
        Assert.Null(result.SenderEmail); // identical Problem+JSON body to expired-with-no-email (FR-003-9)
        Assert.Null(result.Files);
    }

    [Fact]
    public async Task Handle_MalformedLinkId_WrongLengthOrCharset_ReturnsNotFound_EvenWithRow()
    {
        _store.SetupActive(files: [], maxDownloads: 1, downloadsCount: 0, passwordHash: null); // row would exist for any linkId

        var shortResult = await _handler.Handle(new GetPublicTransferQuery("short"), CancellationToken.None);
        Assert.Equal(PublicTransferState.NotFound, shortResult.State);

        var outOfCharsetResult = await _handler.Handle(new GetPublicTransferQuery("ABCDEFGH!"), CancellationToken.None); // 8 chars, outside the LinkId charset (D5)
        Assert.Equal(PublicTransferState.NotFound, outOfCharsetResult.State);
    }

    [Fact]
    public async Task Handle_MalformedLinkId_CorrectLength_BadChar_PostQueryFilter_ReturnsNotFound_TelemetryEmitted()
    {
        // "abcdefg!" is length 8 with one char outside LinkId.Charset — the stub returns a row (it models a directly-seeded CHAR(8) value),
        // so this exercises the post-query filter (transfer is not null && !IsWellFormedLinkId → NotFound) rather than the stub-null branch.
        _store.SetupActive(files: [], maxDownloads: 1, downloadsCount: 0, passwordHash: null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefg!"), CancellationToken.None);

        Assert.Equal(PublicTransferState.NotFound, result.State);
        Assert.Null(result.SenderEmail); // identical Problem+JSON body to expired-with-no-email (FR-003-9)
        Assert.Null(result.Files);

        // AC-003-4: transfer_page_viewed on every load (emitted once); transfer_not_found emitted on the NotFound branch.
        Assert.Single(_telemetryLogger.Entries, e => e.RenderedText.StartsWith(TelemetryEvents.TransferPageViewed));
        Assert.Single(_telemetryLogger.Entries, e => e.RenderedText == TelemetryEvents.TransferNotFound);
    }

    [Fact]
    public async Task Handle_DeletedStatus_ReturnsNotFound()
    {
        _store.SetupStatus(status: 4); // f-delete-transfers (TA-6.4): hard-deletes FileItems + Status=4 → indistinguishable unknown (DECISION A)

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.NotFound, result.State);
        Assert.Null(result.Files); // no byte leak even though the row exists
    }

    // ---- F-PRF-002 US-022-02: scheduledSendAt (FR-022-6) ----

    [Fact]
    public async Task Handle_Scheduled_ReturnsActiveWithFilesAndScheduledSendAt()
    {
        var due = DateTime.UtcNow.AddHours(2);
        var file = new PublicFileItem(Guid.NewGuid(), "a.txt", 100);
        _store.SetupStatus(status: 5, files: [file], scheduledSendAtUtc: due);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.Equal([file], result.Files!.ToArray());
        Assert.Equal(due, result.ScheduledSendAtUtc);
    }

    [Fact]
    public async Task Handle_ActiveStatus_ScheduledSendAtNull_EvenWhenColumnSet()
    {
        _store.SetupStatus(status: 1, files: [], scheduledSendAtUtc: DateTime.UtcNow.AddHours(2));

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.Null(result.ScheduledSendAtUtc);
    }

    [Fact]
    public async Task Handle_TerminalStatus_NoScheduledSendAt()
    {
        _store.SetupStatus(status: 2, scheduledSendAtUtc: DateTime.UtcNow.AddHours(2));

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Expired, result.State);
        Assert.Null(result.ScheduledSendAtUtc);
    }

    // ---- F-UXR-004 US-063-01: expiresAt (FR-063-1, D-32) ----

    private static readonly DateTime StoredExpiry = new(2026, 12, 20, 9, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Handle_Active_FullView_ReturnsStoredExpiresAtUtc()
    {
        _store.SetupStatus(status: 1, files: [], expiresAtUtc: StoredExpiry);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.Equal(StoredExpiry, result.ExpiresAtUtc);
    }

    [Fact]
    public async Task Handle_Scheduled_ReturnsRealExpiresAtUtc()
    {
        _store.SetupStatus(status: 5, files: [], scheduledSendAtUtc: DateTime.UtcNow.AddHours(2), expiresAtUtc: StoredExpiry);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.Equal(StoredExpiry, result.ExpiresAtUtc);
    }

    [Fact]
    public async Task Handle_Active_GateView_ExpiresAtUtcNull()
    {
        _store.SetupStatus(status: 1, files: [], passwordHash: "hash", expiresAtUtc: StoredExpiry);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.True(result.PasswordRequired);
        Assert.Null(result.ExpiresAtUtc);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Handle_TerminalState_ExpiresAtUtcNull(int status)
    {
        _store.SetupStatus(status: status, senderEmail: "alice@example.com", expiresAtUtc: StoredExpiry);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.NotEqual(PublicTransferState.Active, result.State);
        Assert.Null(result.ExpiresAtUtc);
    }

    [Fact]
    public async Task Handle_UnknownLink_ExpiresAtUtcNull()
    {
        _store.Transfer = null;

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(PublicTransferState.NotFound, result.State);
        Assert.Null(result.ExpiresAtUtc);
    }

    // ---- Telemetry (TA-4.2#4 emits column; AC-003-4) ----

    [Fact]
    public async Task Handle_TransferPageViewed_EmittedOnceWithLinkIdHash_NotTheRawId()
    {
        _store.SetupActive(files: [], maxDownloads: 1, downloadsCount: 0, passwordHash: null);

        await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        var pageViewed = Assert.Single(_telemetryLogger.Entries, e => e.RenderedText.StartsWith(TelemetryEvents.TransferPageViewed));
        // linkId hash = lowercase SHA-256 of the raw id (TA-9.4 style) — never the raw 8-char id
        Assert.Equal("9c56cc51b374c3ba189210d5b6d4bf57790d351c96c47c02190ecf1e430635ab", pageViewed.Args[0]?.ToString());
        Assert.DoesNotContain("abcdefgh", pageViewed.RenderedText);
    }

    [Fact]
    public async Task Handle_TransferNotFound_EmittedOnlyOnTheNotFoundBranch()
    {
        _store.Transfer = null;

        await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Contains(_telemetryLogger.Entries, e => e.RenderedText == TelemetryEvents.TransferPageViewed || e.RenderedText.StartsWith(TelemetryEvents.TransferPageViewed));
        var notFound = Assert.Single(_telemetryLogger.Entries, e => e.RenderedText == TelemetryEvents.TransferNotFound);
        Assert.Empty(notFound.Args); // property-free — the 404 case means no row to hash against (D4)
    }

    [Theory]
    [InlineData(1, PublicTransferState.Active)]
    [InlineData(2, PublicTransferState.Expired)]
    [InlineData(3, PublicTransferState.DownloadLimit)]
    [InlineData(4, PublicTransferState.NotFound)] // D3/DECISION A: Status=4 → NotFound (transfer_not_found included)
    [InlineData(0, PublicTransferState.NotFound)] // draft
    [InlineData(6, PublicTransferState.NotFound)] // unlisted status
    public async Task Handle_EachState_EmitsPageViewedAndOnlyNotFoundEmitsTransferNotFound(int status, PublicTransferState expectedState)
    {
        _store.SetupStatus(status: status);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(expectedState, result.State);
        // transfer_page_viewed on every load (TA-4.2#4 emits column) — even terminal states (US-003-5 technical notes).
        Assert.Contains(_telemetryLogger.Entries, e => e.RenderedText.StartsWith(TelemetryEvents.TransferPageViewed));
        var emittedNotFound = _telemetryLogger.Entries.Any(e => e.RenderedText == TelemetryEvents.TransferNotFound);
        Assert.Equal(expectedState == PublicTransferState.NotFound, emittedNotFound); // transfer_not_found only on the NotFound branch — never for Active/Expired/DownloadLimit
    }

    // ---- Public link states: draft ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_Draft_ReturnsNotFound_WithAndWithoutValidToken(bool tokenValid)
    {
        _store.SetupStatus(status: 0, senderEmail: "alice@example.com", files: [new PublicFileItem(Guid.NewGuid(), "a.txt", 10)], passwordHash: "hash", ownerAppUserId: Guid.NewGuid());
        _minter.VerifyResult = tokenValid;

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh", Token: "any.jwt.token"), CancellationToken.None);

        Assert.Equal(PublicTransferState.NotFound, result.State);
        Assert.Null(result.Files);
        Assert.Null(result.From);
        Assert.Null(result.Note);
        Assert.Null(result.SenderEmail);
        Assert.Equal(0, _branding.Calls); // branding is resolved for a live page only
        Assert.Empty(_blobs.Checked);
        Assert.Contains(_telemetryLogger.Entries, e => e.RenderedText == TelemetryEvents.TransferNotFound);
    }

    // ---- T-003-04 (TA-9.6#1): ?t= unlock-token acceptance — a valid token flips passwordRequired to false ----

    [Fact]
    public async Task Handle_Active_Gated_ValidToken_ReturnsPasswordRequiredFalse()
    {
        _store.SetupActive(files: [], maxDownloads: 1, downloadsCount: 0, passwordHash: "hash"); // gated
        _minter.VerifyResult = true; // token is valid (sub matches)

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh", Token: "valid.jwt.token"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.False(result.PasswordRequired); // no re-prompt — a refresh in the same tab skips the card (AC-003-2 server half)
    }

    [Fact]
    public async Task Handle_Active_Gated_JunkToken_ReturnsPasswordRequiredTrue()
    {
        _store.SetupActive(files: [], maxDownloads: 1, downloadsCount: 0, passwordHash: "hash"); // gated
        _minter.VerifyResult = false; // junk/tampered/expired/wrong-sub token → behaves like absent

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh", Token: "garbage"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.True(result.PasswordRequired); // still gated — a bad token is indistinguishable from none (TA-9.6 enumeration safety)
    }

    [Fact]
    public async Task Handle_Active_Gated_TokenPresentButWrongSub_ReturnsPasswordRequiredTrue()
    {
        _store.SetupActive(files: [], maxDownloads: 1, downloadsCount: 0, passwordHash: "hash"); // gated
        _minter.VerifyResult = false; // token is well-formed but sub mismatch → Verify returns false

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh", Token: "valid-jwt-but-different-sub"), CancellationToken.None);

        Assert.True(result.PasswordRequired); // wrong-sub token behaves like absent (D4)
    }

    [Fact]
    public async Task Handle_Active_Ungated_AnyToken_ReturnsPasswordRequiredFalse()
    {
        _store.SetupActive(files: [], maxDownloads: 1, downloadsCount: 0, passwordHash: null); // not gated — no PasswordHash
        _minter.VerifyResult = true; // irrelevant — ungated means no prompt regardless

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh", Token: "whatever"), CancellationToken.None);

        Assert.False(result.PasswordRequired); // ungated + any token → false (D4 formula: gated=false short-circuits)
    }

    [Fact]
    public async Task Handle_Active_Gated_NullToken_ReturnsPasswordRequiredTrue()
    {
        _store.SetupActive(files: [], maxDownloads: 1, downloadsCount: 0, passwordHash: "hash"); // gated
        // Token null — the default for all existing call sites.

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.True(result.PasswordRequired); // no token → still gated (original behavior preserved)
    }

    [Fact]
    public async Task Handle_Active_Gated_ValidTokenOnExpiredStatus_ReturnsExpired_NoTokenShortCircuit()
    {
        _store.SetupStatus(status: 2, senderEmail: "alice@example.com"); // Status=2 Expired — terminal wins (D6/US-003-05)
        _minter.VerifyResult = true; // token is valid but should be ignored — status check runs BEFORE token logic

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh", Token: "valid.jwt.token"), CancellationToken.None);

        Assert.Equal(PublicTransferState.Expired, result.State); // the 410 expired screen beats a valid token (US-003-05)
        Assert.Null(result.Files); // no file rows on a terminal state (no byte leak)
        Assert.Equal("alice@example.com", result.SenderEmail);
    }

    // ---- F-PRF-001 US-021-01: org branding resolved at render time ----

    private static readonly Guid BrandingOwner = Guid.NewGuid();

    [Fact]
    public async Task Branding_ProOwnerWithOrg_ReturnsOrgName() // AC-021-1
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal("Studio Nova", result.OrgName);
        Assert.Equal("Alice", result.From);
    }

    [Fact]
    public async Task Branding_FreeOwnerWithOrg_OrgNameNull() // AC-021-3 / EC-021-5
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("free", "Studio Nova", null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Null(result.OrgName);
    }

    [Fact]
    public async Task Branding_GuestTransfer_OrgNameNull_StoreNotCalled()
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: null);
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Null(result.OrgName);
        Assert.Equal(0, _branding.Calls);
    }

    [Fact]
    public async Task Branding_ProOwnerBlankOrgName_OrgNameNull()
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("pro", "   ", null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Null(result.OrgName);
    }

    [Fact]
    public async Task Branding_ProfileChangedBetweenViews_SecondViewShowsCurrentName() // EC-021-1
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", null);
        var first = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        _branding.Row = new SenderBrandingRow("pro", "Nova Labs", null);
        var second = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal("Studio Nova", first.OrgName);
        Assert.Equal("Nova Labs", second.OrgName);
    }

    private string LogoPath => $"avatars/{BrandingOwner:N}/logo";

    [Fact]
    public async Task Branding_ProLogoBlobExists_OrgLogoUrlMinted()
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", LogoPath);
        _blobs.Exists = true;

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal("Studio Nova", result.OrgName);
        Assert.Equal($"https://acct.example/avatars/{BrandingOwner:N}/logo?sig=x", result.OrgLogoUrl);
        Assert.Equal([LogoPath], _blobs.Checked);
    }

    [Fact]
    public async Task Branding_ProLogoBlobMissing_OrgLogoUrlNull_EmitsBrandingLogoMissing() // EC-021-2
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", LogoPath);
        _blobs.Exists = false;

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal("Studio Nova", result.OrgName);
        Assert.Null(result.OrgLogoUrl);
        Assert.Contains(_telemetryLogger.Entries, e => e.RenderedText == "branding_logo_missing");
    }

    [Fact]
    public async Task Branding_FreeOwnerWithLogoPath_OrgLogoUrlNull_NoBlobCheck() // EC-021-5
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("free", "Studio Nova", LogoPath);
        _blobs.Exists = true;

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Null(result.OrgName);
        Assert.Null(result.OrgLogoUrl);
        Assert.Empty(_blobs.Checked);
        Assert.DoesNotContain(_telemetryLogger.Entries, e => e.RenderedText == "branding_logo_missing");
    }

    [Fact]
    public async Task Branding_ProLogoWithoutOrgName_LogoStillMinted()
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("pro", null, LogoPath);
        _blobs.Exists = true;

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Null(result.OrgName);
        Assert.NotNull(result.OrgLogoUrl);
    }

    [Fact]
    public async Task Branding_NoLogoPath_NoBlobCheck()
    {
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Null(result.OrgLogoUrl);
        Assert.Empty(_blobs.Checked);
    }

    [Fact]
    public async Task Branding_ExpiredTransfer_NoOrgName_StoreNotCalled()
    {
        _store.SetupStatus(status: 2, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", null);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Null(result.OrgName);
        Assert.Equal(0, _branding.Calls);
    }

    // ---- F-PRF-004 (FR-024-3): adsEnabled = feature.ads gate AND sender's current plan ----

    [Fact]
    public async Task Ads_GuestTransfer_FlagOn_AdsEnabledTrue()
    {
        _flags.Values[FeatureGates.Ads] = true;
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com");

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.True(result.AdsEnabled);
    }

    [Fact]
    public async Task Ads_ProOwner_FlagOn_AdsEnabledFalse() // AC-024-2
    {
        _flags.Values[FeatureGates.Ads] = true;
        _users.PlanCode = "pro";
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.False(result.AdsEnabled);
    }

    [Fact]
    public async Task Ads_FlagOff_AdsEnabledFalse() // AC-024-4 (default stub = no flag row → fail closed)
    {
        _users.PlanCode = "free";
        _store.SetupStatus(status: 1, senderEmail: "alice@example.com", ownerAppUserId: BrandingOwner);

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.False(result.AdsEnabled);
    }

    [Fact]
    public async Task Ads_ExpiredTransfer_AdsEnabledFalse_FlagNotRead()
    {
        _flags.Values[FeatureGates.Ads] = true;
        _store.SetupStatus(status: 2, senderEmail: "alice@example.com");

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.False(result.AdsEnabled);
        Assert.Equal(0, _flags.Calls);
    }

    // ---- FR-003-6 / AC-003-2: gate view until a valid unlock token is presented ----

    private static readonly byte[] TokenKey = System.Text.Encoding.UTF8.GetBytes("unit-test-key");

    private static UnlockTokenService Tokens(int dayOffset = 0) =>
        new(TokenKey, () => new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero).AddDays(dayOffset));

    private static string? TokenFor(string kind) => kind switch
    {
        "none" => null,
        "empty" => "",
        "garbage" => "garbage.token.here",
        "otherLink" => Tokens().Mint("bcdefghj"),
        "expired" => Tokens(-8).Mint("abcdefgh"),
        "valid" => Tokens().Mint("abcdefgh"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    [Theory]
    [InlineData("none", 1)]
    [InlineData("empty", 1)]
    [InlineData("garbage", 1)]
    [InlineData("otherLink", 1)]
    [InlineData("expired", 1)]
    [InlineData("none", 5)]
    public async Task Handle_Gated_NotUnlocked_ReturnsGateViewOnly(string kind, int status)
    {
        _flags.Values[FeatureGates.Ads] = true;
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", LogoPath);
        _blobs.Exists = true;
        _store.SetupStatus(status, files: [new PublicFileItem(Guid.NewGuid(), "a.txt", 100), new PublicFileItem(Guid.NewGuid(), "b.txt", 200)],
            maxDownloads: 100, downloadsCount: 13, passwordHash: "hash", ownerAppUserId: BrandingOwner, scheduledSendAtUtc: DateTime.UtcNow.AddHours(2));
        var handler = CreateHandler(maxZipSize: 4294967296, maxDownloads: 100, tokens: Tokens());

        var result = await handler.Handle(new GetPublicTransferQuery("abcdefgh", TokenFor(kind)), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.True(result.PasswordRequired);
        Assert.Equal("Alice", result.From);
        Assert.Equal("Studio Nova", result.OrgName);
        Assert.NotNull(result.OrgLogoUrl);
        Assert.Empty(result.Files!);
        Assert.Null(result.Note);
        Assert.False(result.HasDownloadAll);
        Assert.Null(result.DownloadsLeft);
        Assert.Null(result.ScheduledSendAtUtc);
        Assert.False(result.AdsEnabled);
        Assert.Null(result.SenderEmail);
        Assert.Equal(0, _flags.Calls); // full-view inputs are not resolved for the gate view
        Assert.Single(_telemetryLogger.Entries, e => e.RenderedText.StartsWith(TelemetryEvents.TransferPageViewed));
    }

    [Theory]
    [InlineData("hash", "valid")]
    [InlineData(null, "none")]
    [InlineData(null, "garbage")]
    public async Task Handle_UnlockedOrUngated_ReturnsFullView(string? passwordHash, string kind)
    {
        var due = DateTime.UtcNow.AddHours(2);
        PublicFileItem[] files = [new(Guid.NewGuid(), "a.txt", 100), new(Guid.NewGuid(), "b.txt", 200)];
        _flags.Values[FeatureGates.Ads] = true;
        _store.SetupStatus(5, files: files, maxDownloads: 100, downloadsCount: 13, passwordHash: passwordHash, scheduledSendAtUtc: due);
        var handler = CreateHandler(maxZipSize: 4294967296, maxDownloads: 100, tokens: Tokens());

        var result = await handler.Handle(new GetPublicTransferQuery("abcdefgh", TokenFor(kind)), CancellationToken.None);

        Assert.False(result.PasswordRequired);
        Assert.Equal(files, result.Files!.ToArray());
        Assert.Equal("Hello there", result.Note);
        Assert.True(result.HasDownloadAll);
        Assert.Equal(87, result.DownloadsLeft);
        Assert.Equal(due, result.ScheduledSendAtUtc);
        Assert.True(result.AdsEnabled);
    }

    [Theory]
    [InlineData(2, PublicTransferState.Expired)]
    [InlineData(3, PublicTransferState.DownloadLimit)]
    [InlineData(4, PublicTransferState.NotFound)]
    public async Task Handle_Terminal_Gated_NoToken_ReturnsTerminalState(int status, PublicTransferState expected)
    {
        _store.SetupStatus(status, senderEmail: "alice@example.com", passwordHash: "hash");

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(expected, result.State);
        Assert.False(result.PasswordRequired);
        Assert.Null(result.Files);
    }

    // ---- Stubs ----

    private sealed class StubLogoBlobs : IBlobStore
    {
        public bool Exists { get; set; }
        public List<string> Checked { get; } = [];

        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
        {
            Checked.Add(path);
            return Task.FromResult(Exists);
        }

        public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubLogoMinter : IOrgLogoSasMinter
    {
        public Uri MintOrgLogo(Guid userId) => new($"https://acct.example/avatars/{userId:N}/logo?sig=x");
    }

    private sealed class StubPublicTransferStore : IPublicTransferStore
    {
        public Transfer? Transfer { get; set; }
        public IReadOnlyList<PublicFileItem>? Files { get; set; }

        public Task<(Transfer?, IReadOnlyList<PublicFileItem>)> GetByLinkIdAsync(string linkId, CancellationToken ct)
        {
            // The real store returns a row when the LinkId column matches — any 8-char string could theoretically be stored
            // (seeded directly), so this stub models that: return the row for any length-8 linkId. The handler's D5
            // pre-filter (well-formed charset check) is what keeps malformed IDs on the unknown branch — testable here.
            if (Transfer is null || linkId.Length != 8)
                return Task.FromResult<(Transfer?, IReadOnlyList<PublicFileItem>)>((null, []));
            return Task.FromResult<(Transfer?, IReadOnlyList<PublicFileItem>)>((Transfer, Files ?? []));
        }

        public Task<SingleFileDownloadResult> RecordSingleFileDownloadAsync(Guid transferId, Guid fileId, string? ipHash, string? uaHash, string? userAgentFamily, CancellationToken ct) =>
            Task.FromException<SingleFileDownloadResult>(new NotSupportedException("Not used by GetPublicTransferHandler (T-014); T-003-06's handler tests carry their own stub."));

        public Task<SingleFileDownloadResult> RecordZipDownloadAsync(Guid transferId, string? ipHash, string? uaHash, string? userAgentFamily, CancellationToken ct) =>
            Task.FromException<SingleFileDownloadResult>(new NotSupportedException("Not used by GetPublicTransferHandler (T-014); T-004-02's handler tests carry their own stub."));

        public void SetupActive(IReadOnlyList<PublicFileItem> files, int maxDownloads, int downloadsCount, string? passwordHash) =>
            SetupStatus(status: 1, senderEmail: "alice@example.com", files: files, maxDownloads: maxDownloads, downloadsCount: downloadsCount, passwordHash: passwordHash);

        public void SetupStatus(int status, string? senderEmail = null, IReadOnlyList<PublicFileItem>? files = null, int maxDownloads = -1, int downloadsCount = 0, string? passwordHash = null, long? totalBytesOverride = null, int? fileCountOverride = null, Guid? ownerAppUserId = null, DateTime? scheduledSendAtUtc = null, DateTime? expiresAtUtc = null)
        {
            Files = files;
            Transfer = new Transfer
            {
                Id = Guid.NewGuid(),
                LinkId = "abcdefgh",
                Status = (byte)status,
                SenderName = "Alice",
                OwnerAppUserId = ownerAppUserId,
                SenderEmail = senderEmail,
                Note = "Hello there",
                MaxDownloads = maxDownloads,
                DownloadsCount = downloadsCount,
                PasswordHash = passwordHash,
                TotalBytes = totalBytesOverride ?? (files?.Sum(f => f.SizeBytes) ?? 0),
                FileCount = fileCountOverride ?? (files?.Count ?? 0),
                ExpiresAtUtc = expiresAtUtc ?? DateTime.UtcNow.AddDays(7),
                ScheduledSendAtUtc = scheduledSendAtUtc
            };
        }
    }

    private sealed class StubSenderBrandingStore : ISenderBrandingStore
    {
        public SenderBrandingRow? Row { get; set; }
        public int Calls { get; private set; }

        public Task<SenderBrandingRow?> GetAsync(Guid ownerAppUserId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Row);
        }
    }

    /// <summary>Plan code to features: pro and business have Branding, everything else does not (seed parity, PlanCatalogIntegrationTests).</summary>
    private sealed class StubFeaturesProvider : IFeaturesProvider
    {
        public Task<PlanFeatures> Resolve(string? planCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanFeatures { Branding = planCode is "pro" or "business", Ads = planCode is "free" }); // Ads: test data modelling the spec'd Free row (independent of the seed)
    }

    private sealed class StubFlagResolver : IFlagResolver
    {
        public Dictionary<string, object> Values { get; } = [];
        public int Calls { get; private set; }

        public Task<T> ResolveFlag<T>(string key, T defaultValue, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Values.TryGetValue(key, out var v) && v is T typed ? typed : defaultValue);
        }
    }

    private sealed class StubUserPlanStore : IUserPlanStore
    {
        public string? PlanCode { get; set; }
        public int Calls { get; private set; }

        public Task<string?> GetPlanCodeAsync(Guid userId, CancellationToken cancellationToken) { Calls++; return Task.FromResult(PlanCode); }
    }

    private static ILimitsProvider NewLimits(long maxZipSize, int maxDownloads = 100) => new StubLimitsProvider(maxZipSize, maxDownloads);

    private sealed class StubLimitsProvider(long maxZipSize, int maxDownloads) : ILimitsProvider
    {
        public long MaxZipSize { get; } = maxZipSize;
        public int MaxDownloads { get; } = maxDownloads;

        public Task<LimitsRecord> Resolve(string? planCode, CancellationToken cancellationToken) =>
            Task.FromResult(new LimitsRecord { MaxZipSize = MaxZipSize, MaxDownloads = MaxDownloads });
    }

    /// <summary>T-003-04: stub for IUnlockTokenMinter — returns a configurable verify result so tests can exercise the token branch.</summary>
    private sealed class StubUnlockTokenMinter : IUnlockTokenMinter
    {
        public bool VerifyResult { get; set; } = false;

        public string Mint(string linkId) => $"stub.jwt.{linkId}"; // never called in these tests (no unlock minting here)

        public bool Verify(string? token, string expectedSub) => VerifyResult; // the test controls this to simulate valid/junk/expired tokens
    }

    /// <summary>Records exactly what M.E.L hands to the logger: rendered text + pre-formatted args (same style as WaTelemetryReporterTests).</summary>
    internal sealed class TelemetryRecorder : ILogger<WaTelemetryReporter>
    {
        public record Entry(string RenderedText, object?[] Args);

        public List<Entry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        // Every extension overload funnels into the params overload — one place to record.
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Record(state?.ToString() ?? string.Empty, ExtractArgs(state!));
        public void Log(LogLevel logLevel, EventId eventId, string? message, Exception? exception, params object?[] args) => Record(message ?? string.Empty, args);

        private static object?[] ExtractArgs(object state) =>
            ((state as System.Collections.IEnumerable)?
                .Cast<System.Collections.Generic.KeyValuePair<string, object?>>()
                .Where(kv => kv.Key != "{OriginalFormat}")
                .Select(kv => (object?)kv.Value).ToArray()) ?? [];

        private void Record(string renderedText, object?[] args) => Entries.Add(new Entry(renderedText, args));
    }
}
