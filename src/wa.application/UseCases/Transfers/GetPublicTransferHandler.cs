using MediatR;
using Microsoft.Extensions.Logging;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// T-014 (TA-4.2#4): recipient metadata for GET /api/v1/public/transfers/{linkId}. No auth, no cookie;
/// a page view never mints a SAS and never consumes a download (F-TRF-003 technical notes).
/// </summary>
/// <param name="store">Store that reads the transfer by link id.</param>
/// <param name="limits">Provider of the guest plan's limits.</param>
/// <param name="telemetry">Reporter for the <c>transfer_page_viewed</c> and <c>transfer_not_found</c> events.</param>
/// <param name="tokens">Verifies the unlock token of password-protected transfers.</param>
/// <param name="branding">Store that reads the sender's organization branding.</param>
/// <param name="features">Provider of the sender plan's feature toggles.</param>
/// <param name="blobs">Blob store used to check that the logo blob exists.</param>
/// <param name="logoMinter">Mints the inline read URL of the sender's logo.</param>
/// <param name="users">Store used to resolve the sender's plan.</param>
/// <param name="flags">Resolver for the ads feature gate.</param>
/// <param name="logger">Logger injected for the handler (currently unused).</param>
public sealed class GetPublicTransferHandler(
    IPublicTransferStore store,
    ILimitsProvider limits,
    WaTelemetryReporter telemetry,
    IUnlockTokenMinter tokens,
    ISenderBrandingStore branding,
    IFeaturesProvider features,
    IBlobStore blobs,
    IOrgLogoSasMinter logoMinter,
    IUserPlanStore users,
    IFlagResolver flags,
    ILogger<GetPublicTransferHandler> logger) : IRequestHandler<GetPublicTransferQuery, GetPublicTransferResult>
{
    private readonly IPublicTransferStore _store = store;
    private readonly ILimitsProvider _limits = limits;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly IUnlockTokenMinter _tokens = tokens;
    private readonly ISenderBrandingStore _branding = branding;
    private readonly IFeaturesProvider _features = features;
    private readonly IBlobStore _blobs = blobs;
    private readonly IOrgLogoSasMinter _logoMinter = logoMinter;
    private readonly IUserPlanStore _users = users;
    private readonly IFlagResolver _flags = flags;
    private readonly ILogger<GetPublicTransferHandler> _logger = logger;

    /// <inheritdoc />
    public async Task<GetPublicTransferResult> Handle(GetPublicTransferQuery request, CancellationToken cancellationToken)
    {
        // TA-4.2#4 emits column: transfer_page_viewed on every load — the linkId hash, never the raw 8-char id (TA-9.4 style).
        _telemetry.TransferPageViewed(PiiTransforms.FileName(request.LinkId));

        // One rule for every public route: a link resolves once its transfer has been sent; missing / malformed / draft / deleted → NotFound (FR-003-9).
        var (state, transfer, files) = await PublicTransferLookup.ResolveAsync(_store, request.LinkId, cancellationToken);
        if (transfer is null)
        {
            // transfer_not_found only on the 404 case (AC-003-4).
            _telemetry.LogEvent(TelemetryEvents.TransferNotFound);
            return new GetPublicTransferResult(PublicTransferState.NotFound, SenderEmail: null);
        }

        if (state is PublicTransferState.Expired or PublicTransferState.DownloadLimit)
            return new GetPublicTransferResult(state, SenderEmail: transfer.SenderEmail);

        // T-003-04 (TA-9.6#1): a valid ?t= token flips passwordRequired to false — no re-prompt on refresh.
        // An invalid/expired/wrong-sub/junk token behaves EXACTLY like an absent one (flag stays true, same body — TA-9.6 enumeration safety).
        // Status already won above (D6): the token only matters in this Active branch, so a terminal state always wins over it (US-003-05).
        var gated = transfer.PasswordHash is not null;
        var passwordRequired = gated && (_tokens.Verify(request.Token, request.LinkId) == false);

        // The sender heading (name + org branding) is shown on both the password card and the full page.
        var branding = await SenderBranding.ResolveAsync(_branding, _features, transfer.OwnerAppUserId, cancellationToken);
        string? logoUrl = null;
        if (branding.HasLogo && transfer.OwnerAppUserId is { } ownerId)
        {
            if (await _blobs.ExistsAsync(BlobPaths.OrgLogo(ownerId), cancellationToken))
                logoUrl = _logoMinter.MintOrgLogo(ownerId).ToString();
            else
                _telemetry.LogEvent(TelemetryEvents.BrandingLogoMissing); // EC-021-2: graceful fallback to the name-only header
        }

        // FR-003-6 gate view: the sender heading only; the endpoint maps this result.
        if (passwordRequired)
        {
            return new GetPublicTransferResult(
                PublicTransferState.Active,
                From: transfer.SenderName,
                Files: [],
                PasswordRequired: true,
                OrgName: branding.OrgName,
                OrgLogoUrl: logoUrl);
        }

        // Full view — no file SAS minted at page view, no download consumed.
        var limits = await _limits.Resolve(ILimitsProvider.GuestPlanCode, cancellationToken); // no auth on this endpoint → guest/free plan (TA-3.4: never a literal).
        var adsEnabled = await RecipientAds.ResolveAsync(_flags, _users, _features, transfer.OwnerAppUserId, cancellationToken);

        return new GetPublicTransferResult(
            PublicTransferState.Active,
            From: transfer.SenderName,
            Note: transfer.Note,
            Files: files,
            HasDownloadAll: transfer.FileCount >= 2 && transfer.TotalBytes <= limits.MaxZipSize,
            // T-007-01: -1 sentinel means infinite cap for THIS transfer (FR-003-5 hides the line).
            DownloadsLeft: transfer.MaxDownloads < 0 ? null : transfer.MaxDownloads - transfer.DownloadsCount,
            PasswordRequired: false,
            OrgName: branding.OrgName,
            OrgLogoUrl: logoUrl,
            ScheduledSendAtUtc: transfer.Status == wa.domain.TransferStatus.Scheduled ? transfer.ScheduledSendAtUtc : null,
            AdsEnabled: adsEnabled,
            ExpiresAtUtc: transfer.ExpiresAtUtc);
    }
}
