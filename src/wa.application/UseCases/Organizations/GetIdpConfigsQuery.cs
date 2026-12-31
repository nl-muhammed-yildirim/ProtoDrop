using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Reads the identity-provider configuration of an organization (US-038-01, TA-4.2 #73).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
public sealed record GetIdpConfigsQuery(Guid OrgId, Guid UserId) : IRequest<IdpConfigList>;
