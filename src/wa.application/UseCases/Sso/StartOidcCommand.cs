using MediatR;

namespace wa.application.UseCases.Sso;

/// <summary>Starts the OIDC authorization-code flow (US-038-01, TA-4.2 #43). Only <c>mode=test</c> is built.</summary>
/// <param name="Slug">Organization slug from the route.</param>
/// <param name="UserId">The session user; must be an OrgAdmin of the organization.</param>
/// <param name="Mode">The <c>mode</c> query value.</param>
public sealed record StartOidcCommand(string Slug, Guid UserId, string? Mode) : IRequest<StartOidcResult>;
