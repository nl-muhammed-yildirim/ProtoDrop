using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Deletes a SCIM user (US-039-01, D-53): deactivation by ownership, then the resource is removed.</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="OrgSlug">Organization slug.</param>
/// <param name="Id">The SCIM resource id.</param>
public sealed record ScimDeleteUserCommand(Guid OrgId, string OrgSlug, Guid Id) : IRequest<Unit>;
