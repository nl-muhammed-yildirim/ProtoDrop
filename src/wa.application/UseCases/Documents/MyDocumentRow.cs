namespace wa.application.UseCases.Documents;

/// <summary>One row of the sender's document list (T-030-01-02).</summary>
/// <param name="Id">The document ID.</param>
/// <param name="LinkId">The 8-char link ID the tracking page opens by.</param>
/// <param name="Title">The document title.</param>
/// <param name="Status">The document status byte (<see cref="wa.domain.DocumentStatus"/>).</param>
/// <param name="SignedCount">Signers that have signed.</param>
/// <param name="SignerCount">All signers of the document.</param>
/// <param name="CreatedAtUtc">When the document was created (UTC).</param>
public sealed record MyDocumentRow(Guid Id, string LinkId, string Title, byte Status, int SignedCount, int SignerCount, DateTime CreatedAtUtc);
