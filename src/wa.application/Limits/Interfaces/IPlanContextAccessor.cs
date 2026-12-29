namespace wa.application.Limits;

/// <summary>Handlers read the request's plan through this port only — never AppUser.PlanId, IPlansStore or HttpContext (AC-020-4).</summary>
public interface IPlanContextAccessor
{
    /// <summary>Returns the plan context of the current request, resolving it on first use.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The plan code, limits and features of the session user, or of the default plan for guests.</returns>
    Task<PlanContext> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// US-040-04: the workspace the session's sends are attributed to (the member's assigned active workspace, else General, of the primary org), or null for a guest / personal user.
    /// Default = null (pre-org behavior); only PlanContextAccessor overrides it.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The sending workspace, or <see langword="null"/>.</returns>
    Task<SendingWorkspace?> GetSendingWorkspaceAsync(CancellationToken cancellationToken = default) => Task.FromResult<SendingWorkspace?>(null);

    /// <summary>
    /// US-040-04 (FR-040-8): the plan context for a send attributed to <paramref name="workspaceId"/> (workspace plan → org plan when archived → personal).
    /// Default = the personal plan (<see cref="GetAsync"/>); only PlanContextAccessor overrides it.
    /// </summary>
    /// <param name="workspaceId">Workspace the send is attributed to, or null for a personal send.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The plan code, limits and features that apply to the send.</returns>
    Task<PlanContext> GetForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => GetAsync(cancellationToken);
}
