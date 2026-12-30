using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Renames the organization (T-040-01-04, endpoint 58).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
/// <param name="Name">New name as sent; validated with the create rule.</param>
/// <param name="HasRegion">True when the body carried a region key; the request is then refused.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record UpdateOrganizationCommand(Guid OrgId, Guid UserId, string? Name, bool HasRegion, string? ClientIp) : IRequest<MyOrgSummary>;
