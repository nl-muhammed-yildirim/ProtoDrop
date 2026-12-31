using MediatR;

namespace wa.application.UseCases.Sso;

/// <summary>Starts the OIDC authorization-code flow (US-038-01, TA-4.2 #43). <c>mode=test</c> needs an OrgAdmin session; an absent mode is the member sign-in (US-038-02).</summary>
/// <param name="Slug">Organization slug from the route.</param>
/// <param name="UserId">The session user; required and must be an OrgAdmin for <c>mode=test</c>, null for the member sign-in.</param>
/// <param name="Mode">The <c>mode</c> query value.</param>
public sealed record StartOidcCommand(string Slug, Guid? UserId, string? Mode) : IRequest<StartOidcResult>;
