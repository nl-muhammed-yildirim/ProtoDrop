using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>The owner's view of one album (US-036-01).</summary>
/// <param name="OwnerId">The session user.</param>
/// <param name="AlbumId">The album from the route.</param>
public sealed record GetMyAlbumQuery(Guid OwnerId, Guid AlbumId) : IRequest<GetMyAlbumResult>;

/// <summary>One album with its totals and the owner's upload limits.</summary>
/// <param name="Id">Album id.</param>
/// <param name="LinkId">The public link ID.</param>
/// <param name="Title">Album title.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.AlbumStatus"/>.</param>
/// <param name="ItemCount">Number of items.</param>
/// <param name="SizeBytes">Total bytes of the items.</param>
/// <param name="MaxSizeBytes">The album's cap; null when only the plan quota applies.</param>
/// <param name="MaxTransferSize">The owner's plan limit for one upload.</param>
/// <param name="MaxSingleFile">The owner's plan limit for one file.</param>
/// <param name="MaxEmails">The owner's plan limit for addresses per invite send (MAX_EMAILS).</param>
public sealed record GetMyAlbumResult(Guid Id, string LinkId, string Title, byte Status, int ItemCount, long SizeBytes, long? MaxSizeBytes, long MaxTransferSize, long MaxSingleFile, int MaxEmails);
