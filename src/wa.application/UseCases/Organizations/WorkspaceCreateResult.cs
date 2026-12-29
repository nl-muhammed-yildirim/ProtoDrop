namespace wa.application.UseCases.Organizations;

/// <summary>Outcome of storing a workspace; exactly one value is set.</summary>
/// <param name="PlanCode">The organization's plan code when the workspace was created.</param>
/// <param name="ExistingName">The stored name that already holds the requested one; nothing was written.</param>
public sealed record WorkspaceCreateResult(string? PlanCode, string? ExistingName);
