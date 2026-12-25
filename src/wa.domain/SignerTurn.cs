namespace wa.domain;

/// <summary>Whose turn it is for one signer in the sequential signing chain (US-030-02, FR-030-5). Derived, never stored.</summary>
public enum SignerTurn
{
    /// <summary>This signer is asked to sign now.</summary>
    Active,

    /// <summary>An earlier signer has not signed yet; this signer is not asked yet.</summary>
    Waiting,

    /// <summary>An earlier signer declined; the chain stopped and this signer is never asked.</summary>
    Stopped,

    /// <summary>This signer has signed.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Spec status name (FR-030-2); not a type reference.")]
    Signed,

    /// <summary>This signer declined.</summary>
    Declined,
}
