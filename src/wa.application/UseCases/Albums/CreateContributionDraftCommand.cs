using MediatR;
using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Albums;

/// <summary>Starts an upload into an album (TA-4.2 #42), by a contributor link or by the signed-in owner.</summary>
/// <param name="AlbumId">The album from the route.</param>
/// <param name="ContributorToken">The link token; null or empty when the owner uploads.</param>
/// <param name="UserId">The session user; null when anonymous.</param>
/// <param name="Files">The selected files.</param>
public sealed record CreateContributionDraftCommand(Guid AlbumId, string? ContributorToken, Guid? UserId, IReadOnlyList<CreateDraftFile> Files) : IRequest<ContributionDraftResult>;
