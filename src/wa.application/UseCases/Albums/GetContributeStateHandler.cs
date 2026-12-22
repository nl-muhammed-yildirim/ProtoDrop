using MediatR;
using wa.application.UseCases.Collections;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Albums;

/// <summary>US-036-01: the state behind a contributor link. A closed album still answers, so the page can name it (AC-036-4). No album password is asked.</summary>
/// <param name="store">Persistence port.</param>
/// <param name="albums">Looks the album up by its link ID.</param>
/// <param name="tokens">Token reader.</param>
/// <param name="ownerLimits">Resolves the owner's plan limits.</param>
/// <param name="time">Clock source.</param>
public sealed class GetContributeStateHandler(
    IAlbumContributionStore store,
    IAlbumStore albums,
    ContributorLinkTokens tokens,
    IOwnerPlanLimits ownerLimits,
    TimeProvider time) : IRequestHandler<GetContributeStateQuery, GetContributeStateResult>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly IAlbumStore _albums = albums;
    private readonly ContributorLinkTokens _tokens = tokens;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="AlbumContributionException">NotFound or LinkUpdated.</exception>
    public async Task<GetContributeStateResult> Handle(GetContributeStateQuery request, CancellationToken cancellationToken)
    {
        var album = LinkId.IsWellFormed(request.LinkId) ? await _albums.FindByLinkIdAsync(request.LinkId, cancellationToken) : null;
        var access = await AlbumContributionAccess.ByTokenAsync(_store, _tokens, album, request.Token, _time.GetUtcNow().UtcDateTime, cancellationToken);
        var limits = await _ownerLimits.ForOwnerAsync(access.Album.OwnerAppUserId, cancellationToken);
        return new GetContributeStateResult(access.Album.Id, access.Album.Title, access.Album.Status, access.Token!.Name, limits.MaxTransferSize, limits.MaxSingleFile);
    }
}
