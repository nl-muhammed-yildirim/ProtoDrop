using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>US-036-02 / T-034-01-02: which album items get a thumbnail read URL. Image and video items do; every other type shows its name or a placeholder.</summary>
internal static class AlbumItemThumb
{
    /// <summary>Mints the thumbnail read URL of an image or video item.</summary>
    /// <param name="minter">Mints the album thumbnail read SAS (same lifetime as the grid).</param>
    /// <param name="albumId">The album that holds the item.</param>
    /// <param name="item">The item.</param>
    /// <returns>The thumbnail URL, or null when the item type has no thumbnail.</returns>
    public static Uri? UrlOrNull(IAlbumSasMinter minter, Guid albumId, AlbumItem item)
    {
        var type = item.ContentType ?? string.Empty;
        var hasThumb = type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || type.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
        return hasThumb ? minter.MintAlbumThumb(albumId, item.Id) : null;
    }
}
