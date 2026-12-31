namespace wa.application.UseCases.Sso;

/// <summary>Why a member was refused by the required-group check (US-038-05).</summary>
public enum SsoGroupDenial
{
    /// <summary>The id_token has no <c>groups</c> claim.</summary>
    ClaimMissing,

    /// <summary>The IdP left the claim out because the person is in too many groups; default-deny.</summary>
    Overage,

    /// <summary>The claim does not contain the required group (also when it is empty).</summary>
    NoMatch,
}
