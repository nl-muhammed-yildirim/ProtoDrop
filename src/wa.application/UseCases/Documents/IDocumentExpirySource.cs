namespace wa.application.UseCases.Documents;

/// <summary>T-033-01-02 (EC-033-3): reads the markers of completed documents that retention deleted.</summary>
public interface IDocumentExpirySource
{
    /// <summary>Whether this user owned a completed document with this id that retention deleted.</summary>
    /// <param name="documentId">The asked document.</param>
    /// <param name="ownerId">The asking user.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True when the marker exists.</returns>
    Task<bool> IsExpiredForOwnerAsync(Guid documentId, Guid ownerId, CancellationToken ct);

    /// <summary>Ids of deleted completed documents that had this link; normally none or one.</summary>
    /// <param name="linkId">The public link id as sent by the client.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The deleted document ids.</returns>
    Task<IReadOnlyList<Guid>> FindExpiredByLinkAsync(string linkId, CancellationToken ct);
}
