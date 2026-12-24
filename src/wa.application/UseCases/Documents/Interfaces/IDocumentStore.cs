using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>Persistence port for <see cref="Document"/> rows (US-030-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface IDocumentStore
{
    /// <summary>Checks whether a document with this link ID already exists.</summary>
    /// <param name="linkId">The candidate 8-char link ID.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when the link ID is taken.</returns>
    Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct);

    /// <summary>Inserts the document, its source blob reference and its signers in one save.</summary>
    /// <param name="document">The document to store.</param>
    /// <param name="blobRef">The blob reference of the source file.</param>
    /// <param name="recipients">The signers, in signing order.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the rows are saved.</returns>
    Task AddAsync(Document document, BlobRef blobRef, IReadOnlyList<DocumentRecipient> recipients, CancellationToken ct);

    /// <summary>Reads a document with its signers by public link ID.</summary>
    /// <param name="linkId">The 8-char link ID.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The document with its signers ordered by <see cref="DocumentRecipient.Order"/>; null when no document has this link ID.</returns>
    Task<DocumentWithRecipients?> FindByLinkIdAsync(string linkId, CancellationToken ct);
}

/// <summary>A document with its signers.</summary>
/// <param name="Document">The document row.</param>
/// <param name="Recipients">The signers ordered by signing order.</param>
public sealed record DocumentWithRecipients(Document Document, IReadOnlyList<DocumentRecipient> Recipients);
