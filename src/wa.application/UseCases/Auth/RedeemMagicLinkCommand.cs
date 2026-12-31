using MediatR;

namespace wa.application.UseCases.Auth;

/// <summary>POST /api/v1/auth/magic-link/redeem request (TA-4.2#9). Body: { token }.</summary>
/// <param name="Token">The raw base64 token from the magic-link URL.</param>
public sealed record RedeemMagicLinkCommand(string Token) : IRequest<RedeemMagicLinkResult>
{
    /// <summary>Gets the value of the <c>wa.sso.link</c> cookie (US-038-04, D-44 first link); set by the endpoint, never read from the body.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? SsoLinkCookieValue { get; init; }
}
