using MediatR;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Transfers;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-03 (AC-036-3): anonymous read URL for the original of one album item. Access is the same as <see cref="ListAlbumItemsHandler"/>: a malformed or
/// unknown link, or an item that is not in this album, answers null (TA-9.6: same answer for all); a password album without a valid album-bound token
/// answers gated and mints nothing. The URL is a 30-minute read SAS signed with an attachment Content-Disposition (TA-3.6), so the same URL shows the
/// media in <c>img</c>/<c>video</c> and saves the file when followed. Each mint emits <c>album_item_viewed</c>. A request with a platform hint is a Download tap: it emits <c>album_download</c> instead (US-037-03).
/// </summary>
/// <param name="albums">Persistence port for albums.</param>
/// <param name="items">Read port for album items.</param>
/// <param name="tokens">Verifies album unlock tokens.</param>
/// <param name="minter">Mints the original read URL.</param>
/// <param name="telemetry">Telemetry reporter.</param>
/// <param name="timeProvider">Clock for the expiry stamp.</param>
public sealed class GetAlbumItemUrlHandler(
    IAlbumStore albums, IAlbumItemStore items, IUnlockTokenMinter tokens, IAlbumSasMinter minter, WaTelemetryReporter telemetry, TimeProvider timeProvider)
    : IRequestHandler<GetAlbumItemUrlQuery, AlbumItemUrlResult?>
{
    private readonly IAlbumStore _albums = albums;
    private readonly IAlbumItemStore _items = items;
    private readonly IUnlockTokenMinter _tokens = tokens;
    private readonly IAlbumSasMinter _minter = minter;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = timeProvider;

    /// <inheritdoc />
    public async Task<AlbumItemUrlResult?> Handle(GetAlbumItemUrlQuery request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        var album = await _albums.FindByLinkIdAsync(request.LinkId, cancellationToken);
        if (album is null) return null;

        if (album.PasswordHash is not null && !_tokens.Verify(request.UnlockToken, AlbumUnlockSubject.For(album.Id)))
            return new AlbumItemUrlResult(true, null, null);

        return await AlbumItemUrlMint.MintAsync(_items, _minter, _telemetry, _time, album, request.ItemId, request.Platform, cancellationToken);
    }
}
