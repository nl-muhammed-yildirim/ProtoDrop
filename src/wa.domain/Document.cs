namespace wa.domain;

/// <summary>A document sent to one or more people for signature (F-SGN-001, FR-030-2). TA-3.2 addition: dbo.Document.</summary>
public class Document
{
    /// <summary>Maximum title length in UTF-16 code units; matches the NVARCHAR column width (F-SGN-001).</summary>
    public const int TitleMaxLength = 80;

    /// <summary>Primary key of the document.</summary>
    public Guid Id { get; set; }

    /// <summary>The user who sent the document.</summary>
    public Guid OwnerAppUserId { get; set; }

    /// <summary>Title shown to signers; single line, at most <see cref="TitleMaxLength"/>.</summary>
    public string Title { get; set; } = null!;

    /// <summary>8-char unique public link ID (TA-9.6).</summary>
    public string LinkId { get; set; } = null!;

    /// <summary>The uploaded source file (a blob reference).</summary>
    public Guid SourceBlobRefId { get; set; }

    /// <summary>The converted PDF when the source is not a PDF; null for a PDF source (the PDF is then the source).</summary>
    public Guid? PdfBlobRefId { get; set; }

    /// <summary>0=Draft, 1=Sending, 2=Signed, 3=Completed, 4=Voided; see <see cref="DocumentStatus"/>.</summary>
    public byte Status { get; set; }

    /// <summary>Position of the signer whose turn it is; null until the signing chain tracks it (US-030-02).</summary>
    public int? SequenceIndex { get; set; }

    /// <summary>UTC instant the document was created.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
