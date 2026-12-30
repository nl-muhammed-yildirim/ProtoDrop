namespace wa.application.UseCases.Organizations;

/// <summary>One workspace as shown to an org admin (US-043-01).</summary>
/// <param name="Id">The workspace.</param>
/// <param name="Name">Workspace name.</param>
/// <param name="Description">Optional description.</param>
/// <param name="PlanCode">Code of the plan the workspace runs on.</param>
/// <param name="Status">Stored status; <see cref="wa.domain.Workspace.ActiveStatus"/> or archived.</param>
/// <param name="MemberCount">Number of active members in the workspace.</param>
/// <param name="StorageBytes">Bytes of the workspace's active transfers.</param>
/// <param name="ActiveTransfers">Number of the workspace's active transfers.</param>
/// <param name="CreatedAtUtc">UTC instant the workspace was created.</param>
/// <param name="StorageAllowedBytes">Storage quota that applies to the workspace (override, workspace plan, or org plan when archived); null when not computed.</param>
/// <param name="ActiveTransfersAllowed">Active-transfer cap that applies to the workspace; null when unlimited or not computed.</param>
/// <param name="SentBytes30d">Bytes of the transfers the workspace sent in the last 30 days.</param>
/// <param name="SentCount30d">Number of transfers the workspace sent in the last 30 days.</param>
/// <param name="LimitsOverrides">Present override values by wire key; null or empty when every limit is inherited.</param>
public sealed record WorkspaceSummary(Guid Id, string Name, string? Description, string PlanCode, byte Status, int MemberCount,
    long StorageBytes, int ActiveTransfers, DateTime CreatedAtUtc,
    long? StorageAllowedBytes = null, int? ActiveTransfersAllowed = null, long SentBytes30d = 0, int SentCount30d = 0,
    IReadOnlyDictionary<string, long>? LimitsOverrides = null);
