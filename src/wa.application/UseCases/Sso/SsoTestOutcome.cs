namespace wa.application.UseCases.Sso;

/// <summary>Result of the admin test sign-in (US-038-01, D8). These are redirect query values, not Problem+JSON codes.</summary>
public enum SsoTestOutcome
{
    /// <summary>The id_token validated.</summary>
    Ok,

    /// <summary>The IdP refused the request, or the token failed validation.</summary>
    BadToken,

    /// <summary>The state cookie was missing, expired, tampered with or did not match the request (EC-038-6).</summary>
    StateMismatch,

    /// <summary>The IdP could not be reached or answered with a server error.</summary>
    Upstream,
}
