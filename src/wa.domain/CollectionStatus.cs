namespace wa.domain;

/// <summary>
/// Closed set of <see cref="Collection.Status"/> values (FR-025-3). Byte constants (not an enum) so they compare with the
/// raw <c>byte</c> column property without casts.
/// </summary>
public static class CollectionStatus
{
    /// <summary>Accepting files (stored as 0).</summary>
    public const byte Open = 0;
    /// <summary>Past its due date (stored as 1).</summary>
    public const byte PastDue = 1;
    /// <summary>Closed by the owner (stored as 2).</summary>
    public const byte Closed = 2;
}
