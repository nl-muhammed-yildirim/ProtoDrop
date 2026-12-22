using wa.domain.Privacy;

namespace wa.domain;

/// <summary>
/// The state of one contributor link of an album (F-ALB-003). The link itself is a signed token over <see cref="Id"/> and is never stored.
/// TA-3.2 addition: dbo.ContributorToken.
/// </summary>
public class ContributorToken
{
    /// <summary>Maximum contributor name length in UTF-16 code units; matches the NVARCHAR column width (FR-036-5).</summary>
    public const int NameMaxLength = 100;

    /// <summary>How many days a contributor link is valid after it is issued (ALBUM_CONTRIBUTOR_LINK_DAYS, D-38).</summary>
    public const int LinkDays = 30;

    /// <summary>Primary key of the token row; the id the signed link carries.</summary>
    public Guid Id { get; set; }

    /// <summary>The album the link contributes to.</summary>
    public Guid AlbumId { get; set; }

    /// <summary>Name the contributor typed at the last upload; null when none; PII (TA-9.4).</summary>
    [Pii]
    public string? Name { get; set; }

    /// <summary>UTC instant the link stops working; null means no expiry.</summary>
    public DateTime? ExpiresAtUtc { get; set; }

    /// <summary>UTC instant the link was turned off by a re-issue; null while it is live.</summary>
    public DateTime? RevokedAtUtc { get; set; }
}
