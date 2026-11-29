namespace wa.application.UseCases.Collections;

/// <summary>One page of a collection's submissions with its header and total (TA-4.2 #30).</summary>
/// <param name="Collection">Collection header.</param>
/// <param name="Total">Total number of entries in the collection.</param>
/// <param name="Items">Rows of this page, newest first.</param>
/// <param name="NextCursor">Opaque cursor for the next page; null on the last page.</param>
public sealed record ListEntriesResult(CollectionDashboardHeader Collection, int Total, IReadOnlyList<CollectionEntryRow> Items, string? NextCursor);
