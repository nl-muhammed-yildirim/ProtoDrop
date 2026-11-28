using wa.domain.Privacy;

namespace wa.domain;

/// <summary>One submission of files by a contributor to a collection (F-COL-002, FR-026-6). TA-3.2 addition: dbo.CollectionEntry.</summary>
public class CollectionEntry
{
    /// <summary>Maximum contributor name length in UTF-16 code units; matches the NVARCHAR column width (copies <c>Transfer.SenderName</c>).</summary>
    public const int SenderNameMaxLength = 100;

    /// <summary>Maximum contributor email length in characters; matches the VARCHAR column width (copies <c>Transfer.SenderEmail</c>).</summary>
    public const int SenderEmailMaxLength = 320;

    /// <summary>Primary key of the entry.</summary>
    public Guid Id { get; set; }

    /// <summary>The collection the entry was submitted to.</summary>
    public Guid CollectionId { get; set; }

    /// <summary>Contributor name as typed; null when not given; PII (TA-9.4).</summary>
    [Pii]
    public string? SenderName { get; set; }

    /// <summary>Contributor email, lower-cased; null when not given; PII (TA-9.4).</summary>
    [Pii]
    public string? SenderEmail { get; set; }

    /// <summary>Total size of the entry's files in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Number of files in the entry.</summary>
    public int FileCount { get; set; }

    /// <summary>0=Received, 1=Accepted, 2=Declined, 3=Done; see <see cref="CollectionEntryStatus"/>.</summary>
    public byte Status { get; set; }

    /// <summary>UTC instant the entry was submitted.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>UTC instant the entry was marked done; null until then.</summary>
    public DateTime? DoneAtUtc { get; set; }
}
