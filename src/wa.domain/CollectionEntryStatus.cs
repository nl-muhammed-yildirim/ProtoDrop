namespace wa.domain;

/// <summary>
/// Closed set of <see cref="CollectionEntry.Status"/> values (FR-026-6). Byte constants (not an enum) so they compare with the
/// raw <c>byte</c> column property without casts.
/// </summary>
public static class CollectionEntryStatus
{
    /// <summary>Just submitted, not yet looked at by the owner (stored as 0).</summary>
    public const byte Received = 0;
    /// <summary>The owner accepted the submission (stored as 1).</summary>
    public const byte Accepted = 1;
    /// <summary>The owner declined the submission, or it arrived after the collection closed (stored as 2).</summary>
    public const byte Declined = 2;
    /// <summary>The owner is finished with the submission (stored as 3).</summary>
    public const byte Done = 3;
}
