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

    /// <summary>Days a collection keeps accepting late submissions after its due date (D-29; same for all plans, so not a Limits Registry key). The only source of the grace length (EC-028-1).</summary>
    public const int DueGraceDays = 7;

    /// <summary>The grace window as a <see cref="TimeSpan"/> (<see cref="DueGraceDays"/> days).</summary>
    public static readonly TimeSpan DueGrace = TimeSpan.FromDays(DueGraceDays);

    /// <summary>The latest due instant whose grace end is still a valid <see cref="DateTime"/>: <see cref="DateTime.MaxValue"/> minus <see cref="DueGrace"/>.</summary>
    public static readonly DateTime LatestDueAtUtc = DateTime.MaxValue - DueGrace;

    /// <summary>True when <see cref="GraceEndsAtUtc"/> can represent the grace end of this due instant; a later date would overflow after the write (T-028-03 review).</summary>
    /// <param name="dueAtUtc">The due instant (UTC).</param>
    /// <returns><see langword="true"/> when the due instant is not after <see cref="LatestDueAtUtc"/>.</returns>
    public static bool IsDueAtRepresentable(DateTime dueAtUtc) => dueAtUtc <= LatestDueAtUtc;

    /// <summary>
    /// True when the F-COL-004 timer must flip the collection to PastDue: it is Open and its due instant is not after now (FR-028-1).
    /// A collection without a due date is never past due (FR-028-5). Mirrored in SQL by the collection-due store scan.
    /// </summary>
    /// <param name="status">The stored <see cref="CollectionStatus"/> byte.</param>
    /// <param name="dueAtUtc">The optional due instant (UTC).</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <returns><see langword="true"/> when the collection is Open and due.</returns>
    public static bool IsPastDue(byte status, DateTime? dueAtUtc, DateTime nowUtc) =>
        status == CollectionStatus.Open && dueAtUtc is { } due && due <= nowUtc;

    /// <summary>The instant the grace ends: the due instant plus <see cref="DueGrace"/> (FR-028-2; the due date is the single source, EC-028-4).</summary>
    /// <param name="dueAtUtc">The due instant (UTC).</param>
    /// <returns>The grace end (UTC).</returns>
    public static DateTime GraceEndsAtUtc(DateTime dueAtUtc) => dueAtUtc + DueGrace;

    /// <summary>
    /// True when the F-COL-004 timer must close the collection: it is PastDue and its grace has ended (FR-028-3). Exactly at the grace end counts as ended.
    /// Mirrored in SQL by the collection-due store scan.
    /// </summary>
    /// <param name="status">The stored <see cref="CollectionStatus"/> byte.</param>
    /// <param name="dueAtUtc">The optional due instant (UTC).</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <returns><see langword="true"/> when the collection is PastDue and its grace is over.</returns>
    public static bool IsGraceOver(byte status, DateTime? dueAtUtc, DateTime nowUtc) =>
        status == CollectionStatus.PastDue && dueAtUtc is { } due && GraceEndsAtUtc(due) <= nowUtc;

    /// <summary>True when the owner can re-open a collection in this status (FR-028-4): any status except Open, which is already the target.</summary>
    /// <param name="status">The stored <see cref="CollectionStatus"/> byte.</param>
    /// <returns><see langword="true"/> for PastDue and Closed.</returns>
    public static bool CanReopen(byte status) => status != CollectionStatus.Open;

    /// <summary>True when an entry arrived after the collection's due instant (FR-028-2, US-028-02): computed on read, never stored. No due date is never late (FR-028-5); arriving exactly at the due instant is on time.</summary>
    /// <param name="createdAtUtc">The entry's submit instant (UTC).</param>
    /// <param name="dueAtUtc">The collection's optional due instant (UTC).</param>
    /// <returns><see langword="true"/> when <paramref name="createdAtUtc"/> is after the due instant.</returns>
    public static bool IsLate(DateTime createdAtUtc, DateTime? dueAtUtc) => dueAtUtc is { } due && createdAtUtc > due;
}
