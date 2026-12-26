namespace wa.application.UseCases.Documents;

/// <summary>US-033-01: reads what the final PDF needs about one document. Shared by the API handler and the worker; implemented in wa.infrastructure.Persistence.</summary>
public interface IDocumentFinalSource
{
    /// <summary>Loads the document with exactly the Signature rows of its Signed signers, ordered by signing order (US-033-03: the manifest).</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The context; null when the document is missing.</returns>
    Task<DocumentFinalContext?> GetAsync(Guid documentId, CancellationToken ct);
}

/// <summary>Everything the final PDF needs.</summary>
/// <param name="OwnerAppUserId">The owner's user id.</param>
/// <param name="Status">The document status byte; see <see cref="wa.domain.DocumentStatus"/>.</param>
/// <param name="SourceBlobPath">Blob path of the PDF to merge into (converted PDF when present, else the source).</param>
/// <param name="Signers">Signers that signed, ordered by Order.</param>
public sealed record DocumentFinalContext(Guid OwnerAppUserId, byte Status, string SourceBlobPath, IReadOnlyList<FinalSigner> Signers);

/// <summary>One signature to merge.</summary>
/// <param name="Order">The signer's one-based signing order.</param>
/// <param name="SigBlobPath">Blob path of the signature image.</param>
/// <param name="PageNumber">One-based target page.</param>
/// <param name="SignedAtUtc">The stored sign instant.</param>
public sealed record FinalSigner(int Order, string SigBlobPath, int PageNumber, DateTime SignedAtUtc);
