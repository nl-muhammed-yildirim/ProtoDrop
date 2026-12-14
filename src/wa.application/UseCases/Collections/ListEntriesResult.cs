namespace wa.application.UseCases.Collections;

/// <summary>One page of a collection's submissions with its header and total (TA-4.2 #30).</summary>
/// <param name="Collection">Collection header.</param>
/// <param name="Total">Total number of entries in the collection.</param>
/// <param name="ReceivedCount">Entries still in Received over the whole collection, unfiltered like the total: what waits for the owner's answer (US-068-02).</param>
/// <param name="Items">Rows of this page, newest first.</param>
/// <param name="NextCursor">Opaque cursor for the next page; null on the last page.</param>
public sealed record ListEntriesResult(CollectionDashboardHeader Collection, int Total, int ReceivedCount, IReadOnlyList<CollectionEntryRow> Items, string? NextCursor);
