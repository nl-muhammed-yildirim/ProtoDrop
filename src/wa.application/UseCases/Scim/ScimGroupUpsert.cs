namespace wa.application.UseCases.Scim;

/// <summary>US-039-02: input of <see cref="IScimGroupStore.UpsertAsync"/>. With a null <paramref name="Id"/> the group is created from <paramref name="Create"/>; otherwise <paramref name="Patch"/> is applied to it.</summary>
/// <param name="OrgId">The organization that owns the group.</param>
/// <param name="OrgSlug">Organization slug; it names the audit actor.</param>
/// <param name="Id">The SCIM group id of a PATCH, or null for a create.</param>
/// <param name="Create">The attributes of a create.</param>
/// <param name="Patch">The operations of a PATCH, applied in order inside one transaction.</param>
/// <param name="NowUtc">Time of the request.</param>
public sealed record ScimGroupUpsert(Guid OrgId, string OrgSlug, Guid? Id, ScimGroupWrite? Create, IReadOnlyList<ScimPatchOperation>? Patch, DateTime NowUtc);
