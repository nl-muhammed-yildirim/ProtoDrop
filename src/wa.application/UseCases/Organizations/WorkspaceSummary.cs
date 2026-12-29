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
public sealed record WorkspaceSummary(Guid Id, string Name, string? Description, string PlanCode, byte Status, int MemberCount,
    long StorageBytes, int ActiveTransfers, DateTime CreatedAtUtc);
