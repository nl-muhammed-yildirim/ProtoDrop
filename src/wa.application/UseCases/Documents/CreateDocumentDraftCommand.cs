using MediatR;
using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Documents;

/// <summary>Starts an upload of the PDF to send for signature (US-030-01); stateless like the transfer draft.</summary>
/// <param name="OwnerAppUserId">The session user.</param>
/// <param name="Files">The selected files; exactly one PDF is accepted.</param>
public sealed record CreateDocumentDraftCommand(Guid OwnerAppUserId, IReadOnlyList<CreateDraftFile> Files) : IRequest<CreateDocumentDraftResult>;

/// <summary>POST /api/v1/documents/draft result: one staging slot per file.</summary>
/// <param name="DraftId">Id of the new draft; the upload blob is staged under it.</param>
/// <param name="ExpiresInSec">Seconds the upload URL stays valid (two hours).</param>
/// <param name="Files">One slot per requested file.</param>
public sealed record CreateDocumentDraftResult(Guid DraftId, int ExpiresInSec, IReadOnlyList<CreateDocumentDraftFile> Files);

/// <summary>Upload slot of one file of a document draft.</summary>
/// <param name="FileId">Id of the file within the draft.</param>
/// <param name="UploadUrl">Write URL of the file.</param>
public sealed record CreateDocumentDraftFile(Guid FileId, Uri UploadUrl);
