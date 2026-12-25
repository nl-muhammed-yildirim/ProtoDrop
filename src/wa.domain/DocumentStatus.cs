namespace wa.domain;

/// <summary>
/// Closed set of <see cref="Document.Status"/> values (FR-030-2). Byte constants (not an enum) so they compare with the
/// raw <c>byte</c> column property without casts.
/// </summary>
public static class DocumentStatus
{
    /// <summary>Not sent yet (stored as 0).</summary>
    public const byte Draft = 0;
    /// <summary>Sent; waiting for signers (stored as 1).</summary>
    public const byte Sending = 1;
    /// <summary>At least one signer has signed (stored as 2).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Spec status name (FR-030-2); not a type reference.")]
    public const byte Signed = 2;
    /// <summary>All signers have signed (stored as 3).</summary>
    public const byte Completed = 3;
    /// <summary>Withdrawn by the owner (stored as 4).</summary>
    public const byte Voided = 4;

    /// <summary>True while a document is in flight: sent and still collecting signatures (Sending or Signed).</summary>
    /// <param name="status">The stored <see cref="DocumentStatus"/> byte.</param>
    /// <returns><see langword="true"/> for <see cref="Sending"/> and <see cref="Signed"/>.</returns>
    public static bool IsInFlight(byte status) => status is Sending or Signed;

    /// <summary>Wire name of a stored document status.</summary>
    /// <param name="status">The stored <see cref="DocumentStatus"/> byte.</param>
    /// <returns><c>draft</c>, <c>sending</c>, <c>signed</c>, <c>completed</c> or <c>voided</c>.</returns>
    public static string WireName(byte status) => status switch
    {
        Draft => "draft",
        Sending => "sending",
        Signed => "signed",
        Completed => "completed",
        Voided => "voided",
        _ => "unknown",
    };
}
