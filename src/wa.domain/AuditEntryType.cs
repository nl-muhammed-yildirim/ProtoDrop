namespace wa.domain;

/// <summary>
/// Closed set of <see cref="AuditEntry.Type"/> values (FR-032-1). Byte constants (not an enum) so they compare with the
/// raw <c>byte</c> column property without casts.
/// </summary>
public static class AuditEntryType
{
    /// <summary>A signer opened the document (stored as 0).</summary>
    public const byte Viewed = 0;
    /// <summary>A signer signed (stored as 1).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Spec audit type name (FR-032-1); not a type reference.")]
    public const byte Signed = 1;
    /// <summary>A signer declined (stored as 2).</summary>
    public const byte Declined = 2;
    /// <summary>The owner voided the document (stored as 3).</summary>
    public const byte Voided = 3;

    /// <summary>Wire name of a stored audit entry type.</summary>
    /// <param name="type">The stored <see cref="AuditEntryType"/> byte.</param>
    /// <returns><c>viewed</c>, <c>signed</c>, <c>declined</c>, <c>voided</c> or <c>unknown</c>.</returns>
    public static string WireName(byte type) => type switch
    {
        Viewed => "viewed",
        Signed => "signed",
        Declined => "declined",
        Voided => "voided",
        _ => "unknown",
    };
}
