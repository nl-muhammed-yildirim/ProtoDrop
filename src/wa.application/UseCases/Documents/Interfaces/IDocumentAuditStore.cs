using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>
/// Persistence port for <see cref="AuditEntry"/> rows (US-032-01). Implemented in wa.infrastructure.Persistence.
/// Signed, Declined and Voided entries are NOT written here: the sign, decline and void stores add them with
/// <c>AuditEntry.Signed/Declined/Voided</c> in the same <c>SaveChangesAsync</c> as the state change (AC-032-2, AC-032-4).
/// </summary>
public interface IDocumentAuditStore
{
    /// <summary>Inserts a Viewed entry unless the same recipient already has one in the 24 h before it (FR-032-2, AC-032-5). One atomic statement.</summary>
    /// <param name="viewed">The Viewed entry; <see cref="AuditEntry.Type"/> must be <see cref="AuditEntryType.Viewed"/>.</param>
    /// <param name="recipientId">The viewing recipient; null for an anonymous view (one shared slot per document).</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when a row was inserted; <see langword="false"/> for a duplicate.</returns>
    /// <exception cref="ArgumentException"><paramref name="viewed"/> is not a Viewed entry.</exception>
    Task<bool> TryAddViewAsync(AuditEntry viewed, Guid? recipientId, CancellationToken ct);

    /// <summary>Lists the entries of one document.</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The entries ordered by <see cref="AuditEntry.AtUtc"/>, then <see cref="AuditEntry.Id"/>.</returns>
    Task<IReadOnlyList<AuditEntry>> ListByDocumentAsync(Guid documentId, CancellationToken ct);
}
