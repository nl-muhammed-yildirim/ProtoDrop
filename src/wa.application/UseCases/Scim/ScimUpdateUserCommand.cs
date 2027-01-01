using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Replaces (PUT) or patches (PATCH) a SCIM user (US-039-01, FR-039-4). Exactly one of <paramref name="Replace"/> and <paramref name="Ops"/> is set.</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="OrgSlug">Organization slug.</param>
/// <param name="Id">The SCIM resource id.</param>
/// <param name="Replace">The full new attributes of a PUT, or null.</param>
/// <param name="Ops">The operations of a PATCH, or null.</param>
public sealed record ScimUpdateUserCommand(Guid OrgId, string OrgSlug, Guid Id, ScimUserWrite? Replace, IReadOnlyList<ScimPatchOperation>? Ops) : IRequest<ScimUserResource>;
