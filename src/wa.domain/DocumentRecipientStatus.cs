namespace wa.domain;

/// <summary>
/// Closed set of <see cref="DocumentRecipient.Status"/> values (FR-030-2). Byte constants so they compare with the raw
/// <c>byte</c> column property without casts.
/// </summary>
public static class DocumentRecipientStatus
{
    /// <summary>Has not signed yet (stored as 0).</summary>
    public const byte Pending = 0;
    /// <summary>Has signed (stored as 1).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Spec status name (FR-030-2); not a type reference.")]
    public const byte Signed = 1;
    /// <summary>Declined to sign (stored as 2).</summary>
    public const byte Declined = 2;

    /// <summary>Wire name of a stored signer status.</summary>
    /// <param name="status">The stored <see cref="DocumentRecipientStatus"/> byte.</param>
    /// <returns><c>pending</c>, <c>signed</c> or <c>declined</c>.</returns>
    public static string WireName(byte status) => status switch
    {
        Pending => "pending",
        Signed => "signed",
        Declined => "declined",
        _ => "unknown",
    };
}
