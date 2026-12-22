using MediatR;
using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Albums;

/// <summary>Stores the staged files of an upload in the album (TA-4.2 #43).</summary>
/// <param name="AlbumId">The album from the route.</param>
/// <param name="DraftId">Id of the draft whose staged files are stored.</param>
/// <param name="ContributorToken">The link token; null or empty when the owner uploads.</param>
/// <param name="UserId">The session user; null when anonymous.</param>
/// <param name="ContributorName">Name as typed; null or blank when not given; ignored for the owner.</param>
/// <param name="Files">The staged files with their declared sizes.</param>
public sealed record FinalizeContributionCommand(Guid AlbumId, Guid DraftId, string? ContributorToken, Guid? UserId, string? ContributorName, IReadOnlyList<FinalizeFile> Files)
    : IRequest<FinalizeContributionResult>;

/// <summary>The stored items.</summary>
/// <param name="ItemIds">Ids of the new album items, in upload order.</param>
public sealed record FinalizeContributionResult(IReadOnlyList<Guid> ItemIds);
