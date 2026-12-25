namespace wa.domain;

/// <summary>What a signer sees when they open their link (US-031-04, FR-031-4). Derived, never stored.</summary>
public enum SignerPageState
{
    /// <summary>It is this signer's turn.</summary>
    Active,

    /// <summary>An earlier signer has not signed yet.</summary>
    Waiting,

    /// <summary>This signer has already signed.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Spec status name (FR-030-2); not a type reference.")]
    Signed,

    /// <summary>This signer declined, or an earlier signer declined and the chain stopped.</summary>
    Declined,

    /// <summary>The owner voided the document.</summary>
    Voided,
}
