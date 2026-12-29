namespace wa.application.Limits;

/// <summary>US-040-04: the workspace a signed-in send is attributed to (General workspace of the primary org).</summary>
/// <param name="WorkspaceId">Id of the workspace.</param>
/// <param name="Name">Display name of the workspace.</param>
/// <param name="OrganizationId">Organization the workspace belongs to; null when the source does not know it.</param>
public sealed record SendingWorkspace(Guid WorkspaceId, string Name, Guid? OrganizationId = null);
