namespace wa.application.Ports;

/// <summary>US-036-02 (TA-3.6): 30-minute inline read SAS on one album thumbnail (albums container, permissions r).</summary>
public interface IAlbumSasMinter
{
    /// <summary>Mints a 30-minute inline read URL for the thumbnail of an album item.</summary>
    /// <param name="albumId">The album that holds the item.</param>
    /// <param name="itemId">The album item.</param>
    /// <returns>An absolute read-only SAS URL for the thumbnail blob.</returns>
    Uri MintAlbumThumb(Guid albumId, Guid itemId);
}
