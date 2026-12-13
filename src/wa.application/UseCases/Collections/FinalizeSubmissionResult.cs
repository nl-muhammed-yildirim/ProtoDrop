namespace wa.application.UseCases.Collections;

/// <summary>The stored entry as the contributor sees it right after submitting (TA-4.2 #29 response).</summary>
/// <param name="EntryId">Id of the new entry.</param>
/// <param name="Status">The entry status byte; see <see cref="wa.domain.CollectionEntryStatus"/>.</param>
/// <param name="FileCount">Number of files stored.</param>
/// <param name="SizeBytes">Total size of the stored files in bytes.</param>
/// <param name="CollectorName">The owner's public name (D-34) for the "has been notified" confirmation; null when there is none to show.</param>
public sealed record FinalizeSubmissionResult(Guid EntryId, byte Status, int FileCount, long SizeBytes, string? CollectorName);
