namespace wa.application.Ports;

/// <summary>US-027-02 (TA-3.6): 30-minute attachment read SAS on one collection entry's zip (collections container, permissions r).</summary>
public interface ICollectionZipSasMinter
{
    /// <summary>Mints a 30-minute read URL (Content-Disposition attachment, all.zip) for an entry's zip.</summary>
    /// <param name="collectionId">The collection that received the entry.</param>
    /// <param name="entryId">The entry whose zip is read.</param>
    /// <returns>An absolute read-only SAS URL for the entry zip blob.</returns>
    Uri MintCollectionEntryZip(Guid collectionId, Guid entryId);
}
