namespace wa.application.UseCases.Documents;

/// <summary>T-033-01-02 (D-40): data access of the f-document-retention job.</summary>
public interface IDocumentRetentionStore
{
    /// <summary>Claims the run window (TA-6.1).</summary>
    /// <param name="windowStartUtc">Start of the window; the claim key.</param>
    /// <param name="lockUntilUtc">End of the claim lock.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>False when the window is already taken.</returns>
    Task<bool> TryClaimAsync(DateTime windowStartUtc, DateTime lockUntilUtc, CancellationToken ct);

    /// <summary>Marks the claimed window finished.</summary>
    /// <param name="windowStartUtc">Start of the window.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A task that completes when the claim is updated.</returns>
    Task CompleteClaimAsync(DateTime windowStartUtc, CancellationToken ct);

    /// <summary>Ids of the documents that ended at or before the cutoff, oldest document first.</summary>
    /// <param name="cutoffUtc">Latest end time that is due.</param>
    /// <param name="skip">Ids that already failed in this run.</param>
    /// <param name="batchSize">Largest number of ids returned.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The due document ids.</returns>
    Task<IReadOnlyList<Guid>> GetDueAsync(DateTime cutoffUtc, IReadOnlyCollection<Guid> skip, int batchSize, CancellationToken ct);

    /// <summary>Source, converted PDF and signature paths of a document; not final.pdf or final.failed.</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The blob paths, without duplicates.</returns>
    Task<IReadOnlyList<string>> GetFilePathsAsync(Guid documentId, CancellationToken ct);

    /// <summary>Deletes the document with its signers, signatures, audit entries and blob rows in one transaction.</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="nowUtc">The current UTC time, stamped on the expiry markers.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>False when the document is already gone.</returns>
    Task<bool> DeleteRowsAsync(Guid documentId, DateTime nowUtc, CancellationToken ct);
}
