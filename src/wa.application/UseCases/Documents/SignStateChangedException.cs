namespace wa.application.UseCases.Documents;

/// <summary>US-031-01 (EC-031-5): the signer can no longer sign (voided, not their turn, declined). The endpoint maps it to 409 SIGN_STATE_CHANGED; the client re-reads the state.</summary>
public sealed class SignStateChangedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="SignStateChangedException"/> class.</summary>
    public SignStateChangedException() : base("The signing state changed.") { }
}
