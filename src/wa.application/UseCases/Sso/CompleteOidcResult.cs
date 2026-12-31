namespace wa.application.UseCases.Sso;

/// <summary>Where to send the browser after the callback and which cookies to set.</summary>
/// <param name="RedirectUrl">The SPA URL (test result page or sign-in page with the outcome).</param>
/// <param name="SessionToken">Session token to put in <c>wa.session</c>; null unless the member signed in.</param>
/// <param name="LinkCookieValue">Value of the <c>wa.sso.link</c> cookie to set; null unless the outcome is <c>link_required</c>.</param>
public sealed record CompleteOidcResult(string RedirectUrl, string? SessionToken, string? LinkCookieValue);
