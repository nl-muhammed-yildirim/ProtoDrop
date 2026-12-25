namespace wa.domain;

/// <summary>
/// US-030-04 (FR-030-7, EC-030-4): who may void a document. Pure rule shared by the handler; the store re-checks it atomically.
/// </summary>
public static class DocumentVoid
{
    /// <summary>
    /// A document can be voided while it is in flight, at least one signer is still pending and nobody has declined.
    /// Completed, voided, draft and declined documents are terminal.
    /// </summary>
    /// <param name="documentStatus">The stored <see cref="DocumentStatus"/> byte.</param>
    /// <param name="signers">All signers of the document.</param>
    /// <returns><see langword="true"/> when the owner may void.</returns>
    public static bool CanVoid(byte documentStatus, IReadOnlyList<DocumentRecipient> signers)
    {
        ArgumentNullException.ThrowIfNull(signers);
        return DocumentStatus.IsInFlight(documentStatus)
            && signers.Any(s => s.Status == DocumentRecipientStatus.Pending)
            && !signers.Any(s => s.Status == DocumentRecipientStatus.Declined);
    }
}
