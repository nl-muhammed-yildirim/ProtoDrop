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
    /// <summary>No longer accepting files: the grace after the due date ended (stored as 2).</summary>
    public const byte Closed = 2;

    /// <summary>Wire name of a stored collection status, shared by the API and the collection.status_changed event (F-COL-004).</summary>
    /// <param name="status">The stored <see cref="CollectionStatus"/> byte.</param>
    /// <returns><c>open</c>, <c>pastDue</c> or <c>closed</c>.</returns>
    public static string WireName(byte status) => status == Open ? "open" : status == PastDue ? "pastDue" : "closed";
}
