using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Checks the bearer secret of a SCIM request (US-039-03, EC-039-3).</summary>
/// <param name="OrgSlug">The slug from the route.</param>
/// <param name="Authorization">The raw <c>Authorization</c> header, or null.</param>
public sealed record AuthenticateScimCommand(string OrgSlug, string? Authorization) : IRequest<Guid?>;
