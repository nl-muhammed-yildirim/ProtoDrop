namespace wa.application.UseCases.Organizations;

/// <summary>Outcome of moving a member into a workspace.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="WorkspaceName">The workspace name; null when the workspace was not found.</param>
public sealed record WorkspaceAssignResult(WorkspaceAssignOutcome Outcome, string? WorkspaceName);
