using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-02: the validated input of the store's update. A null member is left unchanged.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="WorkspaceId">The workspace to edit.</param>
/// <param name="ActorId">The acting admin.</param>
/// <param name="Name">Normalized new name, or null.</param>
/// <param name="PlanCode">Trimmed new plan code, or null.</param>
/// <param name="LimitsOverrides">The full new override set (empty clears), or null.</param>
/// <param name="IpHash">Hashed caller address, or null.</param>
public sealed record WorkspaceUpdate(Guid OrgId, Guid WorkspaceId, Guid ActorId, string? Name, string? PlanCode, WorkspaceLimitsOverrides? LimitsOverrides, string? IpHash);
