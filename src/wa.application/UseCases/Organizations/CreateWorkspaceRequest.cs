namespace wa.application.UseCases.Organizations;

/// <summary>HTTP body of <c>POST /api/v1/orgs/{orgId}/workspaces</c> (US-043-01).</summary>
/// <param name="Name">Workspace name, unique in the organization.</param>
/// <param name="Description">Optional description.</param>
public sealed record CreateWorkspaceRequest(string? Name, string? Description);
