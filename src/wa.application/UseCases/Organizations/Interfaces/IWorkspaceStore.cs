namespace wa.application.UseCases.Organizations;

/// <summary>US-043-01: persistence port for the workspaces of an organization.</summary>
public interface IWorkspaceStore
{
    /// <summary>Stores a workspace on the organization's plan, with its audit row, in one transaction.</summary>
    /// <param name="draft">The workspace to store.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The plan code, or the existing name when the name is taken.</returns>
    Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct);

    /// <summary>Lists the organization's workspaces.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The workspaces, ordered by name.</returns>
    Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct);

    /// <summary>Counts the organization's members who have not left, per effective workspace (unassigned, archived or dangling = General).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Member counts keyed by workspace id; workspaces without members are absent.</returns>
    Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct);

    /// <summary>FR-043-5: sums what each workspace of the organization sent since an instant (sent = Active, Expired, DownloadLimit or Deleted; Draft and Scheduled are not).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="sinceUtc">Start of the window (inclusive), compared with the transfer's creation time.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Totals keyed by workspace id; workspaces that sent nothing are absent.</returns>
    Task<IReadOnlyDictionary<Guid, WorkspaceSentTotals>> SumSentByWorkspaceAsync(Guid orgId, DateTime sinceUtc, CancellationToken ct);

    /// <summary>Archives a workspace, re-homes its members to General and writes the audit row, in one transaction.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="workspaceId">The workspace to archive.</param>
    /// <param name="actorId">The acting admin.</param>
    /// <param name="ipHash">Hashed caller address, or null.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome and the number of re-homed members.</returns>
    Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct);

    /// <summary>Moves an active member into a workspace (General stores null) and writes the audit row, in one transaction.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="workspaceId">The target workspace.</param>
    /// <param name="targetUserId">The member to move.</param>
    /// <param name="actorId">The acting admin.</param>
    /// <param name="ipHash">Hashed caller address, or null.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome and the workspace name.</returns>
    Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct);

    /// <summary>Applies the present fields under an update lock and writes one audit row with the limits-only diff, in one transaction; writes nothing when no field changes.</summary>
    /// <param name="update">The validated fields; null members are left unchanged.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome and the resulting workspace state.</returns>
    Task<WorkspaceUpdateResult> UpdateAsync(WorkspaceUpdate update, CancellationToken ct);
}
