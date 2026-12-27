using MediatR;

namespace wa.application.UseCases.Transfers;

/// <summary>POST /api/v1/transfers/draft request — the full staged-file selection (TA-4.2#1).</summary>
/// <param name="Files">Name, size and content type of every file the sender selected.</param>
/// <param name="DraftId">Optional: an existing draft's id in its wire form; the files are minted into that draft (US-064-05, choice 2).</param>
/// <param name="Personal">US-040-04: true = personal send instead of the org workspace; default false.</param>
public sealed record CreateDraftCommand(IReadOnlyList<CreateDraftFile> Files, string? DraftId = null, bool Personal = false) : IRequest<CreateDraftResult>;
