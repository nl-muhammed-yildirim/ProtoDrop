namespace wa.application.UseCases.Organizations;

/// <summary>What <see cref="IOrganizationStore.RenameAsync"/> writes (T-040-01-04).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="ActorId">The OrgAdmin who renames.</param>
/// <param name="Name">The normalized new name.</param>
/// <param name="IpHash">HMAC of the client IP for the audit row; never the raw IP (TA-9.4).</param>
public sealed record OrganizationRename(Guid OrgId, Guid ActorId, string Name, string? IpHash);
