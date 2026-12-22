using MediatR;
using Microsoft.AspNetCore.Identity;
using wa.application.Telemetry;
using wa.application.UseCases.Transfers;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Albums;

/// <summary>
/// Checks an album password (US-034-02) with the transfer rule (TA-9.1: case-sensitive, constant-time hash verify) and mints an
/// album-bound unlock token. No attempt counter in MVP.
/// </summary>
/// <param name="store">Persistence port for albums.</param>
/// <param name="minter">Unlock token minter.</param>
/// <param name="telemetry">Telemetry reporter.</param>
public sealed class UnlockAlbumHandler(IAlbumStore store, IUnlockTokenMinter minter, WaTelemetryReporter telemetry)
    : IRequestHandler<UnlockAlbumCommand, UnlockAlbumResult>
{
    private readonly IAlbumStore _store = store;
    private readonly IUnlockTokenMinter _minter = minter;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    /// <exception cref="AlbumValidationException">The request carried no password.</exception>
    public async Task<UnlockAlbumResult> Handle(UnlockAlbumCommand request, CancellationToken cancellationToken)
    {
        if (request.Password is null) throw AlbumValidationException.ForPasswordMissing();
        if (!LinkId.IsWellFormed(request.LinkId)) return new UnlockAlbumResult(AlbumUnlockState.NotFound);

        var album = await _store.FindByLinkIdAsync(request.LinkId, cancellationToken);
        if (album?.PasswordHash is null) return new UnlockAlbumResult(AlbumUnlockState.NotFound);

        var check = new PasswordHasher<string>().VerifyHashedPassword(album.Id.ToString("n"), album.PasswordHash, request.Password);
        if (check == PasswordVerificationResult.Failed)
        {
            _telemetry.AlbumUnlockFailed(album.Id);
            return new UnlockAlbumResult(AlbumUnlockState.WrongPassword);
        }

        return new UnlockAlbumResult(AlbumUnlockState.Unlocked, _minter.Mint(AlbumUnlockSubject.For(album.Id)));
    }
}
