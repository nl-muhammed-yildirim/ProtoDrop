using MediatR;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Albums;

/// <summary>
/// Anonymous read of an album by link (US-034-01, AC-034-1). A malformed link answers null without a store call; an unknown link
/// answers null too, so the endpoint's 404 carries no enumeration signal.
/// </summary>
/// <param name="store">Persistence port for albums.</param>
public sealed class GetPublicAlbumHandler(IAlbumStore store) : IRequestHandler<GetPublicAlbumQuery, GetPublicAlbumResult?>
{
    private readonly IAlbumStore _store = store;

    /// <inheritdoc />
    public async Task<GetPublicAlbumResult?> Handle(GetPublicAlbumQuery request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        var album = await _store.FindByLinkIdAsync(request.LinkId, cancellationToken);
        return album is null ? null : new GetPublicAlbumResult(album.Title, album.Status);
    }
}
