using MediatR;
using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Collections;

/// <summary>Anonymous request to start a submission to a collection (TA-4.2 #28).</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
/// <param name="Files">The selected files; empty when the contributor sends none.</param>
public sealed record CreateSubmissionDraftCommand(string LinkId, IReadOnlyList<CreateDraftFile> Files) : IRequest<CreateDraftResult?>;
