using wa.application.Limits;

namespace wa.application.Ports;

/// <summary>US-040-04 (FR-040-8): resolves the workspace a signed-in send is attributed to and the plan codes behind a workspace.</summary>
public interface IWorkspacePlanStore
{
    /// <summary>
    /// Returns the member's assigned active workspace, else the General workspace (active), of the user's primary org when the user is a non-deleted user with an active membership (LeftAtUtc null) of that org.
    /// Any miss (no primary org, not a member, no active General workspace) returns null = personal send.
    /// </summary>
    /// <param name="userId">Id of the signed-in user.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The sending workspace, or <see langword="null"/> for a personal send.</returns>
    Task<SendingWorkspace?> GetSendingWorkspaceAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Returns the workspace plan code, the org plan code and the workspace active flag, or null when no workspace row exists.</summary>
    /// <param name="workspaceId">Id of the workspace.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The plan codes, or <see langword="null"/> when no workspace row exists.</returns>
    Task<WorkspacePlanCodes?> GetPlanCodesAsync(Guid workspaceId, CancellationToken cancellationToken);
}
