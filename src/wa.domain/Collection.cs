namespace wa.domain;

/// <summary>A collection that receives files from other people through a public link (F-COL-001, FR-025-3). TA-3.2 addition: dbo.Collection.</summary>
public class Collection
{
    /// <summary>Maximum title length in UTF-16 code units; matches the NVARCHAR column width (D-23).</summary>
    public const int TitleMaxLength = 80;

    /// <summary>Maximum description length in UTF-16 code units; matches the NVARCHAR column width (D-23).</summary>
    public const int DescriptionMaxLength = 500;

    /// <summary>Primary key of the collection.</summary>
    public Guid Id { get; set; }

    /// <summary>The user who owns the collection.</summary>
    public Guid OwnerAppUserId { get; set; }

    /// <summary>Title shown to contributors; single line, at most <see cref="TitleMaxLength"/>.</summary>
    public string Title { get; set; } = null!;

    /// <summary>Optional description shown to contributors, at most <see cref="DescriptionMaxLength"/>; null when not given.</summary>
    public string? Description { get; set; }

    /// <summary>Optional due date (UTC); set by a later story.</summary>
    public DateTime? DueAtUtc { get; set; }

    /// <summary>0=Open, 1=PastDue, 2=Closed; see <see cref="CollectionStatus"/>.</summary>
    public byte Status { get; set; }

    /// <summary>8-char unique public link ID (TA-9.6).</summary>
    public string LinkId { get; set; } = null!;

    /// <summary>UTC instant the collection was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>UTC instant the collection was closed; null while open.</summary>
    public DateTime? ClosedAtUtc { get; set; }
}
