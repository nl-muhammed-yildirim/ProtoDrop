using MediatR;

namespace wa.application.UseCases.Sso;

/// <summary>Finishes the OIDC test flow (US-038-01, TA-4.2 #44). Returns the page the browser is sent to and the cookies to set.</summary>
/// <param name="Slug">Organization slug from the route.</param>
/// <param name="UserId">The session user, or null when there is no session.</param>
/// <param name="CookieValue">Value of the <c>wa.sso.state</c> cookie; may be null.</param>
/// <param name="Code">The <c>code</c> query value.</param>
/// <param name="State">The <c>state</c> query value.</param>
/// <param name="Error">The <c>error</c> query value; its text is never shown.</param>
public sealed record CompleteOidcCommand(string Slug, Guid? UserId, string? CookieValue, string? Code, string? State, string? Error) : IRequest<CompleteOidcResult>
{
    /// <summary>Gets the raw client IP; only its HMAC reaches the audit row of a refused sign-in (TA-9.4).</summary>
    public string? ClientIp { get; init; }
}
