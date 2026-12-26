using wa.domain.Privacy;

namespace wa.domain;

/// <summary>A signer of a <see cref="Document"/>, in signing order (F-SGN-001, FR-030-2). TA-3.2 addition: dbo.DocumentRecipient.</summary>
public class DocumentRecipient
{
    /// <summary>Primary key of the signer row.</summary>
    public Guid Id { get; set; }

    /// <summary>The document the signer was asked to sign.</summary>
    public Guid DocumentId { get; set; }

    /// <summary>Signer email address, normalized lowercase; PII (TA-9.4).</summary>
    [Pii]
    public string Address { get; set; } = null!;

    /// <summary>1-based signing order, no gaps.</summary>
    public int Order { get; set; }

    /// <summary>0=Pending, 1=Signed, 2=Declined; see <see cref="DocumentRecipientStatus"/>.</summary>
    public byte Status { get; set; }

    /// <summary>UTC instant the signer signed; null until then.</summary>
    public DateTime? SignedAtUtc { get; set; }

    /// <summary>Longest decline reason in characters (US-031-03, FR-031-6).</summary>
    public const int DeclineReasonMaxLength = 200;

    /// <summary>Optional reason the signer gave when declining (US-031-03); null when none. Free text, shown only to the sender.</summary>
    public string? DeclineReason { get; set; }
}
