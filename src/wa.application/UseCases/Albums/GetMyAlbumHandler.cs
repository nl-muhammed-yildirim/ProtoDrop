using MediatR;
using wa.application.UseCases.Collections;

namespace wa.application.UseCases.Albums;

/// <summary>US-036-01: reads one album for its owner. Someone else's album answers like an unknown one.</summary>
/// <param name="store">Persistence port.</param>
/// <param name="ownerLimits">Resolves the owner's plan limits.</param>
public sealed class GetMyAlbumHandler(IAlbumContributionStore store, IOwnerPlanLimits ownerLimits) : IRequestHandler<GetMyAlbumQuery, GetMyAlbumResult>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;

    /// <inheritdoc />
    /// <exception cref="AlbumContributionException">The album is unknown or not the user's.</exception>
    public async Task<GetMyAlbumResult> Handle(GetMyAlbumQuery request, CancellationToken cancellationToken)
    {
        var album = await AlbumContributionAccess.OwnedAsync(_store, request.AlbumId, request.OwnerId, cancellationToken);
        var totals = (await _store.GetTotalsAsync([album.Id], cancellationToken)).GetValueOrDefault(album.Id);
        var limits = await _ownerLimits.ForOwnerAsync(album.OwnerAppUserId, cancellationToken);
        return new GetMyAlbumResult(album.Id, album.LinkId, album.Title, album.Status, totals.ItemCount, totals.SizeBytes, album.MaxSizeBytes, limits.MaxTransferSize, limits.MaxSingleFile, limits.MaxEmails);
    }
}
