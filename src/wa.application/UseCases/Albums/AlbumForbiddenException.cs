namespace wa.application.UseCases.Albums;

/// <summary>US-034-01 (AC-034-2, D-38): the viewer's plan does not include albums.
/// The endpoint maps it to 403 FORBIDDEN, keeping the closed code list intact.</summary>
public sealed class AlbumForbiddenException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="AlbumForbiddenException"/> class.</summary>
    public AlbumForbiddenException() : base("Albums require Pro.") { }
}
