using MediatR;
using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Collections;

/// <summary>Anonymous request to finalize a submission to a collection (TA-4.2 #29).</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
/// <param name="DraftId">Id of the draft whose staged files are finalized, from the route.</param>
/// <param name="SenderName">Contributor name as typed; null or blank when not given.</param>
/// <param name="SenderEmail">Contributor email as typed; null or blank when not given.</param>
/// <param name="Files">The staged files with their declared sizes.</param>
public sealed record FinalizeSubmissionCommand(string LinkId, Guid DraftId, string? SenderName, string? SenderEmail, IReadOnlyList<FinalizeFile> Files)
    : IRequest<FinalizeSubmissionResult?>;
