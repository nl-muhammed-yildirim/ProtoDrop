using wa.domain.Privacy;

namespace wa.domain;

/// <summary>One file in a shared album (F-ALB-003, FR-036-1). TA-3.2 addition: dbo.AlbumItem.</summary>
public class AlbumItem
{
    /// <summary>Maximum original file name length in UTF-16 code units; matches the NVARCHAR column width (copies <c>FileItem.OriginalName</c>).</summary>
    public const int OriginalNameMaxLength = 500;

    /// <summary>Maximum contributor name length in UTF-16 code units; matches the NVARCHAR column width (FR-036-5).</summary>
    public const int ContributorNameMaxLength = 100;

    /// <summary>
    /// Maximum size in bytes of the thumbnail the uploader's browser makes (ALBUM_THUMB_MAX_SIZE, D-39). The same on every plan, like <c>ContributorToken.LinkDays</c>;
    /// the server skips a larger thumbnail and never blocks the original because of it. Thumbnails do not count toward the album cap or the storage quota.
    /// </summary>
    public const int ThumbMaxBytes = 100 * 1024;

    /// <summary>Primary key of the item.</summary>
    public Guid Id { get; set; }

    /// <summary>The album that holds the item.</summary>
    public Guid AlbumId { get; set; }

    /// <summary>The blob reference of the stored file.</summary>
    public Guid BlobRefId { get; set; }

    /// <summary>File name as uploaded; PII (TA-9.4).</summary>
    [Pii]
    public string OriginalName { get; set; } = null!;

    /// <summary>Size of the file in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Content type the uploader declared; any type is accepted (EC-036-1).</summary>
    public string? ContentType { get; set; }

    /// <summary>Name the contributor typed; null when not given or when the owner uploaded; PII (TA-9.4).</summary>
    [Pii]
    public string? ContributorName { get; set; }

    /// <summary>Position of the item in the album.</summary>
    public int SortOrder { get; set; }

    /// <summary>UTC instant the item was stored.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
