namespace wa.application.UseCases.Billing;

/// <summary>Effective limits shown in the public catalogue (US-066-01). A null value means unlimited.</summary>
/// <param name="MaxTransferSize">Maximum transfer size in bytes.</param>
/// <param name="MaxSingleFile">Maximum single file size in bytes.</param>
/// <param name="StorageQuota">Storage quota in bytes.</param>
/// <param name="RetentionDays">Days a transfer stays available.</param>
/// <param name="MaxDownloads">Maximum downloads per transfer, or null for unlimited.</param>
/// <param name="MaxEmails">Maximum email recipients per transfer.</param>
/// <param name="ActiveTransfersMax">Maximum active transfers, or null for unlimited.</param>
public sealed record PlanCatalogLimits(long MaxTransferSize, long MaxSingleFile, long StorageQuota, int RetentionDays, int? MaxDownloads, int MaxEmails, int? ActiveTransfersMax);
