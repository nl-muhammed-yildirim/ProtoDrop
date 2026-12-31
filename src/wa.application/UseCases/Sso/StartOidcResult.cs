namespace wa.application.UseCases.Sso;

/// <summary>Where to send the browser after the start route.</summary>
/// <param name="RedirectUrl">The IdP authorize URL, or the result page when discovery failed.</param>
/// <param name="CookieValue">Value of the state cookie to set; null when no flow was started.</param>
public sealed record StartOidcResult(string RedirectUrl, string? CookieValue);
