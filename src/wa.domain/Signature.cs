namespace wa.domain;

/// <summary>The signature image a signer applied to a document (F-SGN-002, FR-031-1..3). TA-3.2 addition: dbo.Signature. One row per signer.</summary>
public class Signature
{
    /// <summary>
    /// Largest accepted signature image in bytes (1 MB, EC-031-3 / FR-031-1). A spec constant for every plan, like
    /// <c>Collection.MaxEntries</c>: the signer is anonymous and has no plan context (Open-Decisions D3, SIGNATURE_MAX_BYTES).
    /// </summary>
    public const int MaxImageBytes = 1_048_576;

    /// <summary>Primary key of the signature.</summary>
    public Guid Id { get; set; }

    /// <summary>The signer row the signature belongs to; unique.</summary>
    public Guid DocumentRecipientId { get; set; }

    /// <summary>How it was made; see <see cref="SignMethod"/>.</summary>
    public byte Method { get; set; }

    /// <summary>Blob reference of the stored image.</summary>
    public Guid SigBlobRefId { get; set; }

    /// <summary>1-based page the signature is placed on (page 1, bottom-left, FR-031-2).</summary>
    public int PageNumber { get; set; } = 1;

    /// <summary>UTC server instant the signer signed (FR-031-3).</summary>
    public DateTime SignedAtUtc { get; set; }
}
