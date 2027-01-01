using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Reads one SCIM user (US-039-01).</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="Id">The SCIM resource id.</param>
public sealed record ScimGetUserQuery(Guid OrgId, Guid Id) : IRequest<ScimUserResource>;
