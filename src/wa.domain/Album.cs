namespace wa.domain;

/// <summary>A shared album that people open through a public link (F-ALB-001, FR-034). Albums never expire. TA-3.2 addition: dbo.Album.</summary>
public class Album
{
    /// <summary>Maximum title length in UTF-16 code units; matches the NVARCHAR column width (F-ALB-001).</summary>
    public const int TitleMaxLength = 80;

    /// <summary>Primary key of the album.</summary>
    public Guid Id { get; set; }

    /// <summary>The user who owns the album.</summary>
    public Guid OwnerAppUserId { get; set; }

    /// <summary>Title shown on the album page; single line, at most <see cref="TitleMaxLength"/>.</summary>
    public string Title { get; set; } = null!;

    /// <summary>PBKDF2 hash of the optional album password (TA-9.1); null when the album has none.</summary>
    public string? PasswordHash { get; set; }

    /// <summary>Optional upload size cap in bytes; null means the owner's plan storage quota (US-034-01, AC-034-4).</summary>
    public long? MaxSizeBytes { get; set; }

    /// <summary>Optional cover image (a blob reference); null until an item is chosen as the cover (EC-034-3).</summary>
    public Guid? CoverBlobRefId { get; set; }

    /// <summary>0=Active, 1=Closed; see <see cref="AlbumStatus"/>.</summary>
    public byte Status { get; set; }

    /// <summary>8-char unique public link ID (TA-9.6).</summary>
    public string LinkId { get; set; } = null!;

    /// <summary>UTC instant the album was created.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
