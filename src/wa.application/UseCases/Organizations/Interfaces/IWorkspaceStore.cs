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

    /// <summary>Counts the organization's members who have not left.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of active members.</returns>
    Task<int> CountActiveMembersAsync(Guid orgId, CancellationToken ct);
}
