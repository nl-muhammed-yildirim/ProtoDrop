using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>What the contribute page needs to render (US-036-01). The album is named by its public link ID; the token proves the right to add.</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
/// <param name="Token">The contributor link token; may be null.</param>
public sealed record GetContributeStateQuery(string LinkId, string? Token) : IRequest<GetContributeStateResult>;

/// <summary>The contribute page state.</summary>
/// <param name="AlbumId">Album id, for the upload routes.</param>
/// <param name="Title">Album title.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.AlbumStatus"/>.</param>
/// <param name="ContributorName">Name typed at the last upload; null when none (FR-036-5).</param>
/// <param name="MaxTransferSize">The owner's plan limit for one upload.</param>
/// <param name="MaxSingleFile">The owner's plan limit for one file.</param>
public sealed record GetContributeStateResult(Guid AlbumId, string Title, byte Status, string? ContributorName, long MaxTransferSize, long MaxSingleFile);
