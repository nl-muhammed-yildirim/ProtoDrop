namespace wa.domain;

/// <summary>A collection that receives files from other people through a public link (F-COL-001, FR-025-3). TA-3.2 addition: dbo.Collection.</summary>
public class Collection
{
    /// <summary>Maximum title length in UTF-16 code units; matches the NVARCHAR column width (D-23).</summary>
    public const int TitleMaxLength = 80;

    /// <summary>COLLECTION_MAX_ENTRIES, D-37: stored entries per collection; same for all plans.</summary>
    public const int MaxEntries = 200;

    /// <summary>Maximum description length in UTF-16 code units; matches the NVARCHAR column width (D-23).</summary>
    public const int DescriptionMaxLength = 500;

    /// <summary>Default for <see cref="RequireName"/> when the owner leaves the toggle untouched (FR-025-1): contributors must give a name.</summary>
    public const bool DefaultRequireName = true;

    /// <summary>Default for <see cref="RequireEmail"/> when the owner leaves the toggle untouched (FR-025-1): an email is optional.</summary>
    public const bool DefaultRequireEmail = false;

    /// <summary>Default for <see cref="RequireFiles"/> when the owner leaves the toggle untouched (FR-025-1): contributors must add files.</summary>
    public const bool DefaultRequireFiles = true;

    /// <summary>Primary key of the collection.</summary>
    public Guid Id { get; set; }

    /// <summary>The user who owns the collection.</summary>
    public Guid OwnerAppUserId { get; set; }

    /// <summary>Title shown to contributors; single line, at most <see cref="TitleMaxLength"/>.</summary>
    public string Title { get; set; } = null!;

    /// <summary>Optional description shown to contributors, at most <see cref="DescriptionMaxLength"/>; null when not given.</summary>
    public string? Description { get; set; }

    /// <summary>Optional due date (UTC instant): end of the picked day in the collector's browser time zone (D-24); null = Open forever (FR-028-5).</summary>
    public DateTime? DueAtUtc { get; set; }

    /// <summary>0=Open, 1=PastDue, 2=Closed; see <see cref="CollectionStatus"/>.</summary>
    public byte Status { get; set; }

    /// <summary>8-char unique public link ID (TA-9.6).</summary>
    public string LinkId { get; set; } = null!;

    /// <summary>UTC instant the collection was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>UTC instant the collection was closed; null while open.</summary>
    public DateTime? ClosedAtUtc { get; set; }

    /// <summary>Contributors must provide a name (FR-025-1); see <see cref="DefaultRequireName"/>. Applied by the create handler, not by an initializer.</summary>
    public bool RequireName { get; set; }

    /// <summary>Contributors must provide an email (FR-025-1); see <see cref="DefaultRequireEmail"/>.</summary>
    public bool RequireEmail { get; set; }

    /// <summary>Contributors must provide at least one file (FR-025-1); see <see cref="DefaultRequireFiles"/>.</summary>
    public bool RequireFiles { get; set; }
}
