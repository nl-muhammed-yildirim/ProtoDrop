namespace wa.application.Ports;

/// <summary>US-036-02, US-036-03 (TA-3.6): 30-minute read SAS on one album thumbnail (inline) or original (attachment); albums container, permissions r.</summary>
public interface IAlbumSasMinter
{
    /// <summary>Mints a 30-minute inline read URL for the thumbnail of an album item.</summary>
    /// <param name="albumId">The album that holds the item.</param>
    /// <param name="itemId">The album item.</param>
    /// <returns>An absolute read-only SAS URL for the thumbnail blob.</returns>
    Uri MintAlbumThumb(Guid albumId, Guid itemId);

    /// <summary>Mints a 30-minute read URL for the original file of an album item, signed with the given Content-Disposition.</summary>
    /// <param name="albumId">The album that holds the item.</param>
    /// <param name="itemId">The album item.</param>
    /// <param name="respContentDisposition">Value signed into the SAS <c>rscd</c> (an attachment disposition with the original name).</param>
    /// <returns>An absolute read-only SAS URL for the original blob.</returns>
    Uri MintAlbumFile(Guid albumId, Guid itemId, string respContentDisposition);
}
