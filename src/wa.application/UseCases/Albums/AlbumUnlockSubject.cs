namespace wa.application.UseCases.Albums;

/// <summary>
/// The <c>sub</c> claim of an album unlock token (D-38, TA-9.1). Link IDs are unique only per table, so the subject is the
/// prefixed album row id: a transfer token never opens an album, and an album token never opens a transfer or another album.
/// </summary>
public static class AlbumUnlockSubject
{
    /// <summary>Builds the token subject for one album.</summary>
    /// <param name="albumId">Row id of the album.</param>
    /// <returns><c>album:</c> followed by the 32-character id.</returns>
    public static string For(Guid albumId) => "album:" + albumId.ToString("n");
}
