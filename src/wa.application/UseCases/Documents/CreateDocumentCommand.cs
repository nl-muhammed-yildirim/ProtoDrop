using MediatR;
using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Documents;

/// <summary>Creates a document from a staged PDF and sends it to the first signer (US-030-01, TA-4.2 #34).</summary>
/// <param name="OwnerAppUserId">The session user who sends the document.</param>
/// <param name="DraftId">Id of the draft whose staged file is stored.</param>
/// <param name="Files">The staged file with its declared size; exactly one.</param>
/// <param name="Title">Raw title from the request body.</param>
/// <param name="Signers">Signer emails in signing order, as typed.</param>
public sealed record CreateDocumentCommand(Guid OwnerAppUserId, Guid DraftId, IReadOnlyList<FinalizeFile> Files, string? Title, IReadOnlyList<string?> Signers)
    : IRequest<CreateDocumentResult>;

/// <summary>The created document as returned to the owner. It carries no signer emails.</summary>
/// <param name="Id">Primary key of the document.</param>
/// <param name="LinkId">The minted 8-char public link ID.</param>
/// <param name="Title">The stored (normalized) title.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.DocumentStatus"/>.</param>
/// <param name="SignerCount">Number of signers.</param>
/// <param name="CreatedAtUtc">UTC creation instant.</param>
public sealed record CreateDocumentResult(Guid Id, string LinkId, string Title, byte Status, int SignerCount, DateTime CreatedAtUtc);
