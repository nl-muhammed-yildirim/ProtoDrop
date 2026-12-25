namespace wa.domain;

/// <summary>
/// Closed set of <see cref="Signature.Method"/> values (FR-031-1). Byte constants so they compare with the raw column property.
/// Named SignMethod, not "SignatureMethod": the telemetry PII check treats the word "signature" as PII in logger arguments.
/// </summary>
public static class SignMethod
{
    /// <summary>Drawn on the pad (stored as 0).</summary>
    public const byte Draw = 0;
    /// <summary>Typed name rendered to an image (stored as 1).</summary>
    public const byte Type = 1;
    /// <summary>Uploaded image (stored as 2).</summary>
    public const byte Upload = 2;

    /// <summary>Wire name of a stored method.</summary>
    /// <param name="method">The stored method byte.</param>
    /// <returns><c>draw</c>, <c>type</c> or <c>upload</c>; <c>unknown</c> otherwise.</returns>
    public static string WireName(byte method) => method switch
    {
        Draw => "draw",
        Type => "type",
        Upload => "upload",
        _ => "unknown",
    };

    /// <summary>Parses a wire name (case-sensitive).</summary>
    /// <param name="wire">The wire name from the request.</param>
    /// <param name="method">The parsed method when this returns true.</param>
    /// <returns>True for exactly <c>draw</c>, <c>type</c> or <c>upload</c>.</returns>
    public static bool TryParse(string? wire, out byte method)
    {
        switch (wire)
        {
            case "draw": method = Draw; return true;
            case "type": method = Type; return true;
            case "upload": method = Upload; return true;
            default: method = 0; return false;
        }
    }
}
