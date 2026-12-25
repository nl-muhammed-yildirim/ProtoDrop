using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>US-030-01: reads what the signer request email needs about one document. Implemented in wa.infrastructure.Persistence.</summary>
public interface IDocumentSignerEmailStore
{
    /// <summary>Loads the document with its owner and all its signers in signing order.</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The context; null when the document or owner row is missing.</returns>
    Task<DocumentSignerEmailContext?> GetAsync(Guid documentId, CancellationToken ct);
}

/// <summary>Everything the signer request email needs.</summary>
/// <param name="Title">Document title (user input).</param>
/// <param name="LinkId">The document's public link ID.</param>
/// <param name="Status">The document status byte; see <see cref="wa.domain.DocumentStatus"/>.</param>
/// <param name="OwnerEmail">The owner's address; the suppression key and the unsubscribe token subject; PII (TA-9.4).</param>
/// <param name="OwnerDisplayName">The owner's display name; may be empty; PII (TA-9.4).</param>
/// <param name="OwnerAppUserId">The owner's user id; the key for the sender-branding read.</param>
/// <param name="Signers">All signers of the document ordered by Order; addresses are PII (TA-9.4).</param>
public sealed record DocumentSignerEmailContext(
    string Title, string LinkId, byte Status, string OwnerEmail, string OwnerDisplayName, Guid OwnerAppUserId, IReadOnlyList<DocumentRecipient> Signers);
