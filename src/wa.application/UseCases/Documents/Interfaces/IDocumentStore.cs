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

    /// <summary>Reads the signature method of every signer of a document that has a Signature row (US-033-03 tracking manifest).</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>Recipient id to <see cref="SignMethod"/> byte; empty when nobody has signed.</returns>
    Task<IReadOnlyDictionary<Guid, byte>> ListSignMethodsAsync(Guid documentId, CancellationToken ct);

    /// <summary>
    /// Signs for one signer in one transaction (US-031-01): document status, signer status, blob reference, signature row and audit entry.
    /// <paramref name="writeBlob"/> runs only after the row locks are held, so a losing double-click never overwrites the winner's blob.
    /// </summary>
    /// <param name="attempt">The rows to store.</param>
    /// <param name="writeBlob">Uploads the signature image; if it throws, nothing is committed.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome; only <see cref="SignOutcomeKind.Signed"/> stored anything.</returns>
    Task<SignOutcome> TrySignAsync(SignAttempt attempt, Func<CancellationToken, Task> writeBlob, CancellationToken ct);

    /// <summary>Declines for one signer in one transaction (US-031-03): signer status, reason and the Declined audit entry.</summary>
    /// <param name="attempt">The rows to store.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome; only <see cref="DeclineOutcome.Declined"/> stored anything.</returns>
    Task<DeclineOutcome> TryDeclineAsync(DeclineAttempt attempt, CancellationToken ct);

    /// <summary>Voids in one transaction (US-030-04): document status and the Voided audit entry.</summary>
    /// <param name="attempt">The rows to store.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome; only <see cref="VoidOutcome.Voided"/> stored anything.</returns>
    Task<VoidOutcome> TryVoidAsync(VoidAttempt attempt, CancellationToken ct);

    /// <summary>The owner's documents, newest first (CreatedAtUtc DESC, Id DESC keyset, TA-4.1.4), with signed and total signer counts (T-030-01-02).</summary>
    /// <param name="ownerId">The session user.</param>
    /// <param name="afterUtc">CreatedAtUtc of the last row of the previous page; null for the first page.</param>
    /// <param name="afterIdExcluded">Id of the last row of the previous page; breaks ties on equal timestamps.</param>
    /// <param name="take">Rows to read (the handler asks for limit + 1).</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>At most <paramref name="take"/> rows.</returns>
    Task<IReadOnlyList<MyDocumentRow>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct);
}

/// <summary>Everything one void needs, built by the handler (US-030-04).</summary>
/// <param name="DocumentId">The document being voided.</param>
/// <param name="Audit">The Voided audit entry saved in the same transaction.</param>
/// <param name="NowUtc">The server instant used for the audit entry.</param>
public sealed record VoidAttempt(Guid DocumentId, AuditEntry Audit, DateTime NowUtc);

/// <summary>How a void attempt ended.</summary>
public enum VoidOutcome
{
    /// <summary>The void was stored.</summary>
    Voided,

    /// <summary>The document was already voided; nothing was stored.</summary>
    AlreadyVoided,

    /// <summary>The document state no longer allows voiding (completed, declined, draft or nobody pending).</summary>
    StateChanged,
}

/// <summary>Everything one decline needs, built by the handler (US-031-03).</summary>
/// <param name="DocumentId">The document being declined.</param>
/// <param name="RecipientId">The signer.</param>
/// <param name="Reason">The trimmed reason; null when blank.</param>
/// <param name="Audit">The Declined audit entry saved in the same transaction.</param>
/// <param name="NowUtc">The server instant used for the audit entry.</param>
public sealed record DeclineAttempt(Guid DocumentId, Guid RecipientId, string? Reason, AuditEntry Audit, DateTime NowUtc);

/// <summary>How a decline attempt ended.</summary>
public enum DeclineOutcome
{
    /// <summary>The decline was stored.</summary>
    Declined,

    /// <summary>The signer had already declined; nothing was stored.</summary>
    AlreadyDeclined,

    /// <summary>The document or signer state no longer allows declining.</summary>
    StateChanged,
}

/// <summary>A document with its signers.</summary>
/// <param name="Document">The document row.</param>
/// <param name="Recipients">The signers ordered by signing order.</param>
public sealed record DocumentWithRecipients(Document Document, IReadOnlyList<DocumentRecipient> Recipients);

/// <summary>Everything one sign needs, built by the handler (US-031-01).</summary>
/// <param name="DocumentId">The document being signed.</param>
/// <param name="RecipientId">The signer.</param>
/// <param name="Signature">The signature row to store.</param>
/// <param name="Blob">The blob reference of the signature image.</param>
/// <param name="Audit">The Signed audit entry saved in the same transaction (AC-032-2).</param>
/// <param name="NowUtc">The server instant used for the signer row, the signature and the audit entry.</param>
public sealed record SignAttempt(Guid DocumentId, Guid RecipientId, Signature Signature, BlobRef Blob, AuditEntry Audit, DateTime NowUtc);

/// <summary>How a sign attempt ended.</summary>
public enum SignOutcomeKind
{
    /// <summary>The signature was stored.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Spec status name (FR-030-2); not a type reference.")]
    Signed,

    /// <summary>The signer had already signed; nothing was stored (EC-031-1).</summary>
    AlreadySigned,

    /// <summary>The document or signer state no longer allows signing (voided, completed, declined, draft).</summary>
    StateChanged,
}

/// <summary>Result of <see cref="IDocumentStore.TrySignAsync"/>.</summary>
/// <param name="Kind">How the attempt ended.</param>
/// <param name="SignedAtUtc">The stored sign instant for <see cref="SignOutcomeKind.Signed"/> and <see cref="SignOutcomeKind.AlreadySigned"/>; null otherwise.</param>
/// <param name="Completed">True when this sign was the last one and the document is now Completed (US-033-01).</param>
public sealed record SignOutcome(SignOutcomeKind Kind, DateTime? SignedAtUtc, bool Completed = false);
