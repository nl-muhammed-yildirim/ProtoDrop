namespace wa.application.UseCases.Albums;

/// <summary>Result of setting an album cover (T-036-02-02).</summary>
public enum AlbumCoverOutcome
{
    /// <summary>The cover is stored.</summary>
    Set,

    /// <summary>The album is unknown or not the user's; nothing is written.</summary>
    NotFound,

    /// <summary>The item is not in this album; nothing is written.</summary>
    NotInAlbum
}
