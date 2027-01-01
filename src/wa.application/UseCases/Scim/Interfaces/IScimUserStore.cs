namespace wa.application.UseCases.Scim;

/// <summary>
/// US-039-01 (D-49, D11): persistence port of the SCIM user resources. Every method takes the organization id and scopes by it, so one
/// organization never sees or changes another organization's resources (EC-039-2). Ownership rules (D-50 to D-55) live in the implementation.
/// </summary>
public interface IScimUserStore
{
    /// <summary>Reads one resource.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="id">The SCIM resource id.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The resource, or null when the organization has none with this id.</returns>
    Task<ScimUserResource?> GetAsync(Guid orgId, Guid id, CancellationToken ct);

    /// <summary>Lists resources ordered by creation time.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="filter">The optional filter.</param>
    /// <param name="startIndex">1-based index of the first resource.</param>
    /// <param name="count">Page size; 0 returns only the total.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The page and the total.</returns>
    Task<ScimUserPage> ListAsync(Guid orgId, ScimUserFilter? filter, int startIndex, int count, CancellationToken ct);

    /// <summary>Creates a resource, and the account when none exists (rules a to e of the plan).</summary>
    /// <param name="request">The create input.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The stored resource.</returns>
    /// <exception cref="ScimRequestException">The userName is taken in this organization (409 <c>uniqueness</c>).</exception>
    Task<ScimCreateResult> CreateAsync(ScimCreate request, CancellationToken ct);

    /// <summary>Replaces or patches a resource and applies the ownership rules to the account.</summary>
    /// <param name="request">The update input.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome; a null resource means not found.</returns>
    Task<ScimUpdateResult> UpdateAsync(ScimUpdate request, CancellationToken ct);

    /// <summary>Deactivates the account side by ownership, then removes the resource. Never sets <c>DeletedAtUtc</c>.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="orgSlug">Organization slug; it names the audit actor.</param>
    /// <param name="id">The SCIM resource id.</param>
    /// <param name="nowUtc">Time of the request.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>True when the resource existed and was removed.</returns>
    Task<bool> DeleteAsync(Guid orgId, string orgSlug, Guid id, DateTime nowUtc, CancellationToken ct);

    /// <summary>Counts the active resources that point at an account of the organization.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of provisioned users.</returns>
    Task<int> CountProvisionedAsync(Guid orgId, CancellationToken ct);
}
