namespace wa.application.UseCases.Albums;

/// <summary>The public view of an album: title, status and whether the password gate applies. Never the owner, hash, size or expiry (TA-9.6).</summary>
/// <param name="Title">Album title; null while the password gate applies.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.AlbumStatus"/>.</param>
/// <param name="PasswordRequired">True when the album has a password and no valid unlock token was presented.</param>
public sealed record GetPublicAlbumResult(string? Title, byte Status, bool PasswordRequired);
