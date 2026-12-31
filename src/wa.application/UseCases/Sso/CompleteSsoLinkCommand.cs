using MediatR;

namespace wa.application.UseCases.Sso;

/// <summary>
/// D-44: runs after a successful normal sign-in that carried the <c>wa.sso.link</c> cookie. Returns the <c>ssoLink</c> wire value:
/// <c>linked</c>, <c>conflict</c>, <c>other_account</c>, <c>unconfirmed</c> or <c>expired</c>.
/// </summary>
/// <param name="UserId">The account that just signed in.</param>
/// <param name="CookieValue">Value of the <c>wa.sso.link</c> cookie.</param>
public sealed record CompleteSsoLinkCommand(Guid UserId, string? CookieValue) : IRequest<string>;
