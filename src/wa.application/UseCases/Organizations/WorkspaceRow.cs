namespace wa.application.UseCases.Organizations;

/// <summary>One stored workspace joined with its plan code.</summary>
/// <param name="Id">The workspace.</param>
/// <param name="Name">Workspace name.</param>
/// <param name="Description">Optional description.</param>
/// <param name="PlanCode">Code of the workspace's plan.</param>
/// <param name="Status">Stored status.</param>
/// <param name="CreatedAtUtc">UTC instant the workspace was created.</param>
public sealed record WorkspaceRow(Guid Id, string Name, string? Description, string PlanCode, byte Status, DateTime CreatedAtUtc);
