namespace wa.domain.Telemetry;

/// <summary>US-040-04: PII-safe attribution label of a send (org workspace vs personal), used as a telemetry property and event-payload value.</summary>
public static class TransferAttribution
{
    /// <summary>The send is attributed to an org workspace.</summary>
    public const string Org = "org";

    /// <summary>The send is personal (or a guest send).</summary>
    public const string Personal = "personal";

    /// <summary>Maps the attribution flag to its label.</summary>
    /// <param name="orgAttributed">True when the send is attributed to an org workspace.</param>
    /// <returns>"org" or "personal".</returns>
    public static string Of(bool orgAttributed) => orgAttributed ? Org : Personal;
}
