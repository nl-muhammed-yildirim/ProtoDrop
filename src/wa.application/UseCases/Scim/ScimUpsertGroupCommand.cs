using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Creates (POST) or patches (PATCH) a SCIM group (US-039-02). With a null <paramref name="Id"/> <paramref name="Create"/> is set; otherwise <paramref name="Ops"/> is.</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="OrgSlug">Organization slug.</param>
/// <param name="Id">The SCIM group id of a PATCH, or null for a create.</param>
/// <param name="Create">The attributes of a create, or null.</param>
/// <param name="Ops">The operations of a PATCH, or null.</param>
public sealed record ScimUpsertGroupCommand(Guid OrgId, string OrgSlug, Guid? Id, ScimGroupWrite? Create, IReadOnlyList<ScimPatchOperation>? Ops) : IRequest<ScimGroupResource>;
