namespace wa.application.UseCases.Sso;

/// <summary>Result of a member SSO sign-in (US-038-02, D2). These are redirect query values, not Problem+JSON codes.</summary>
public enum SsoMemberOutcome
{
    /// <summary>A session was minted.</summary>
    SignedIn,

    /// <summary>The email matches an existing account that must first prove itself by a normal sign-in (D-44).</summary>
    LinkRequired,

    /// <summary>The matching account is already linked to another subject.</summary>
    LinkConflict,

    /// <summary>The person may not use SSO here: deleted account, no JIT entitlement or the JIT gate refused.</summary>
    NotEntitled,

    /// <summary>The person is outside the group the organization requires for SSO (US-038-05).</summary>
    NotInGroup,

    /// <summary>The IdP refused the request or the token failed validation (EC-038-1, EC-038-2).</summary>
    BadToken,

    /// <summary>The state cookie was missing, expired, tampered with or did not match (EC-038-6).</summary>
    StateMismatch,

    /// <summary>The IdP could not be reached or answered with a server error (EC-038-5).</summary>
    Upstream,

    /// <summary>The organization is unknown or has no Entra configuration.</summary>
    Unavailable,
}
