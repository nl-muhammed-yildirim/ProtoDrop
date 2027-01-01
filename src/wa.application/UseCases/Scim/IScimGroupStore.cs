namespace wa.application.UseCases.Scim;

/// <summary>US-039-02 port: persistence of SCIM group resources and their members. Every call is scoped by the organization id; a group never grants anything (D-58).</summary>
public interface IScimGroupStore
{
    /// <summary>Reads one group of the organization.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="id">The SCIM group id.</param>
    /// <param name="withMembers">False to leave the member list out.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The group, or null when it does not exist in the organization.</returns>
    Task<ScimGroupResource?> GetAsync(Guid orgId, Guid id, bool withMembers, CancellationToken ct);

    /// <summary>Lists groups with paging, oldest first.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="filter">The optional filter.</param>
    /// <param name="startIndex">1-based index of the first resource.</param>
    /// <param name="count">Page size; zero returns the total only.</param>
    /// <param name="withMembers">False to leave the member lists out.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The page.</returns>
    Task<ScimGroupPage> ListAsync(Guid orgId, ScimGroupFilter? filter, int startIndex, int count, bool withMembers, CancellationToken ct);

    /// <summary>Creates a group, or applies a PATCH to one, in one transaction that also writes the audit row.</summary>
    /// <param name="request">The request.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The result; null when a PATCH names a group that does not exist in the organization.</returns>
    /// <exception cref="ScimRequestException">The name is taken (409), a member is not a user of the organization (400), or an operation is not valid.</exception>
    Task<ScimGroupWriteResult?> UpsertAsync(ScimGroupUpsert request, CancellationToken ct);

    /// <summary>Deletes a group; its member rows go with it.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="orgSlug">Organization slug; it names the audit actor.</param>
    /// <param name="id">The SCIM group id.</param>
    /// <param name="nowUtc">Time of the request.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>False when the group does not exist in the organization.</returns>
    Task<bool> DeleteAsync(Guid orgId, string orgSlug, Guid id, DateTime nowUtc, CancellationToken ct);
}
