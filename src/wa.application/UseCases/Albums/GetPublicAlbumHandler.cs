using MediatR;
using wa.application.Telemetry;
using wa.application.UseCases.Transfers;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Albums;

/// <summary>
/// Anonymous read of an album by link (US-034-01, AC-034-1). A malformed link answers null without a store call; an unknown link
/// answers null too, so the endpoint's 404 carries no enumeration signal. A password album without a valid album-bound token
/// answers gated, with the title withheld (US-034-02). An album that is not gated emits album_opened (US-037-01).
/// </summary>
/// <param name="store">Persistence port for albums.</param>
/// <param name="tokens">Verifies album unlock tokens.</param>
/// <param name="telemetry">Emits album_opened (US-037-01).</param>
public sealed class GetPublicAlbumHandler(IAlbumStore store, IUnlockTokenMinter tokens, WaTelemetryReporter telemetry) : IRequestHandler<GetPublicAlbumQuery, GetPublicAlbumResult?>
{
    private readonly IAlbumStore _store = store;
    private readonly IUnlockTokenMinter _tokens = tokens;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    public async Task<GetPublicAlbumResult?> Handle(GetPublicAlbumQuery request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        var album = await _store.FindByLinkIdAsync(request.LinkId, cancellationToken);
        if (album is null) return null;

        var gated = album.PasswordHash is not null && !_tokens.Verify(request.UnlockToken, AlbumUnlockSubject.For(album.Id));
        if (!gated) _telemetry.AlbumOpened(album.Id, request.IsMobile);
        return new GetPublicAlbumResult(gated ? null : album.Title, album.Status, gated);
    }
}
