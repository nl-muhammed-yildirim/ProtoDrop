namespace wa.application.UseCases.Transfers;

/// <summary>Result of GetPublicTransferQuery — the endpoint maps this to HTTP; the handler stays pure CQRS. Only the Active branch carries payload fields; terminal states never do (no byte leak).</summary>
/// <param name="State">Which public state the link is in (active, expired and so on).</param>
/// <param name="From">Active only.</param>
/// <param name="Note">Full view only (after unlock when a password is set). JSON null when the sender left it empty.</param>
/// <param name="Files">Full view only; empty on the gate view, null on terminal states.</param>
/// <param name="HasDownloadAll">Full view only (after unlock when a password is set).</param>
/// <param name="DownloadsLeft">Full view only (after unlock when a password is set). Null when the cap is ∞.</param>
/// <param name="PasswordRequired">Active only.</param>
/// <param name="SenderEmail">Terminal bodies render it into Problem+JSON details (FR-003-8/9).</param>
/// <param name="OrgName">Active only — sender's org when their plan has Branding (F-PRF-001).</param>
/// <param name="OrgLogoUrl">Active only — 30-min inline read SAS when branding is on and the blob exists.</param>
/// <param name="ScheduledSendAtUtc">Full view only (after unlock when a password is set). Set only for Status Scheduled (F-PRF-002).</param>
/// <param name="AdsEnabled">Full view only (after unlock when a password is set). True when recipients of this transfer see advertising (FR-024-3).</param>
/// <param name="ExpiresAtUtc">Full view only (after unlock when a password is set). The transfer's stored expiry instant, UTC (D-32, FR-063-1); null on the gate view and terminal states.</param>
public sealed record GetPublicTransferResult(
    PublicTransferState State,
    string? From = null,
    string? Note = null,
    IReadOnlyList<PublicFileItem>? Files = null,
    bool HasDownloadAll = false,
    int? DownloadsLeft = null,
    bool PasswordRequired = false,
    string? SenderEmail = null,
    string? OrgName = null,
    string? OrgLogoUrl = null,
    DateTime? ScheduledSendAtUtc = null,
    bool AdsEnabled = false,        // Active only — FR-024-3
    DateTime? ExpiresAtUtc = null);
