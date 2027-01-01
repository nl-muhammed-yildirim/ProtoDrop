using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Creates a SCIM user (US-039-01, FR-039-3).</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="OrgSlug">Organization slug.</param>
/// <param name="Write">The parsed attributes.</param>
public sealed record ScimCreateUserCommand(Guid OrgId, string OrgSlug, ScimUserWrite Write) : IRequest<ScimUserResource>;
