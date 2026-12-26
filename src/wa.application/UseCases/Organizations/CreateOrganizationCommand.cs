using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Creates an organization for the signed-in Business user (US-040-01, endpoint 50).</summary>
/// <param name="AppUserId">The session user who becomes the first OrgAdmin.</param>
/// <param name="Name">Raw name from the request body.</param>
/// <param name="Slug">Raw slug from the request body; null derives it from the name.</param>
/// <param name="Region">Raw region from the request body; null applies the default (D-41).</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record CreateOrganizationCommand(Guid AppUserId, string? Name, string? Slug, string? Region, string? ClientIp) : IRequest<CreateOrganizationResult>;
