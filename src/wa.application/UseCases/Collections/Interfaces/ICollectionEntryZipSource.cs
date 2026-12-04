namespace wa.application.UseCases.Collections;

/// <summary>US-027-02: one deep read of an entry's owner, owner plan and files, shared by the API handler and the f-zip entry trigger.</summary>
public interface ICollectionEntryZipSource
{
    /// <summary>Loads the zip source of one entry. Performs no owner check; the caller decides.</summary>
    /// <param name="collectionId">Collection the entry must belong to.</param>
    /// <param name="entryId">The entry to zip.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The source, with files in SortOrder; null when the entry is not in that collection.</returns>
    Task<EntryZipSource?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct);
}
