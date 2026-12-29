namespace wa.application.UseCases.Organizations;

/// <summary>A validated workspace to be stored, with what its audit row needs (US-043-01).</summary>
/// <param name="Id">New workspace id.</param>
/// <param name="OrgId">The organization.</param>
/// <param name="ActorId">The admin who creates it.</param>
/// <param name="Name">Normalized name.</param>
/// <param name="Description">Normalized description; null when blank.</param>
/// <param name="IpHash">Hashed caller address; null when unknown.</param>
/// <param name="CreatedAtUtc">UTC instant of creation.</param>
public sealed record WorkspaceDraft(Guid Id, Guid OrgId, Guid ActorId, string Name, string? Description, string? IpHash, DateTime CreatedAtUtc);
