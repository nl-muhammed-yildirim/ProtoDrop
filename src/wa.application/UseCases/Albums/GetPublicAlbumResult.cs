namespace wa.application.UseCases.Albums;

/// <summary>The public view of an album: title and status only. No owner, password flag, size or expiry (TA-9.6).</summary>
/// <param name="Title">Album title.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.AlbumStatus"/>.</param>
public sealed record GetPublicAlbumResult(string Title, byte Status);
