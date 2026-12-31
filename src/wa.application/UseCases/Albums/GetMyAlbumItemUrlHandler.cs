using MediatR;
using wa.application.Ports;
using wa.application.Telemetry;

namespace wa.application.UseCases.Albums;

/// <summary>
/// T-036-02-02: the owner's read URL of one album item: the same 30-minute attachment read SAS as <see cref="GetAlbumItemUrlHandler"/>, with no password.
/// An unknown album or another user's album fails like an unknown one; a malformed id or an item of another album answers null.
/// </summary>
/// <param name="store">Persistence port for the owner check.</param>
/// <param name="items">Read port for album items.</param>
/// <param name="minter">Mints the original read URL.</param>
/// <param name="telemetry">Telemetry reporter.</param>
/// <param name="timeProvider">Clock for the expiry stamp.</param>
public sealed class GetMyAlbumItemUrlHandler(
    IAlbumContributionStore store, IAlbumItemStore items, IAlbumSasMinter minter, WaTelemetryReporter telemetry, TimeProvider timeProvider)
    : IRequestHandler<GetMyAlbumItemUrlQuery, AlbumItemUrlResult?>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly IAlbumItemStore _items = items;
    private readonly IAlbumSasMinter _minter = minter;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = timeProvider;

    /// <inheritdoc />
    /// <exception cref="AlbumContributionException">Unknown album, or not the owner's.</exception>
    public async Task<AlbumItemUrlResult?> Handle(GetMyAlbumItemUrlQuery request, CancellationToken cancellationToken)
    {
        var album = await AlbumContributionAccess.OwnedAsync(_store, request.AlbumId, request.OwnerId, cancellationToken);
        return await AlbumItemUrlMint.MintAsync(_items, _minter, _telemetry, _time, album, request.ItemId, request.Platform, cancellationToken);
    }
}
