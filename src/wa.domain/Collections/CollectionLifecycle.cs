namespace wa.domain.Collections;

/// <summary>Pure lifecycle rules for a collection (F-COL-001 / F-COL-004); the clock is always passed in.</summary>
public static class CollectionLifecycle
{
    /// <summary>
    /// The status a new collection starts in: <see cref="CollectionStatus.PastDue"/> when the due instant is not after now (EC-025-4),
    /// otherwise <see cref="CollectionStatus.Open"/>. No due date stays Open (FR-028-5). <c>&lt;=</c> matches the F-COL-004 timer predicate.
    /// </summary>
    /// <param name="dueAtUtc">The optional due instant (UTC).</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <returns>The initial <see cref="CollectionStatus"/> byte.</returns>
    public static byte InitialStatus(DateTime? dueAtUtc, DateTime nowUtc) =>
        dueAtUtc is { } due && due <= nowUtc ? CollectionStatus.PastDue : CollectionStatus.Open;
}
