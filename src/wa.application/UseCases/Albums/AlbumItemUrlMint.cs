using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>
/// Shared mint of the original read URL of one album item (US-036-03, T-036-02-02): used by the public handler after its link and token checks and by the owner handler after its owner check.
/// </summary>
internal static class AlbumItemUrlMint
{
    private const int TtlMinutes = 30;

    /// <summary>Mints the 30-minute attachment read URL and emits the view or download event.</summary>
    /// <param name="items">Read port for album items.</param>
    /// <param name="minter">Mints the original read URL.</param>
    /// <param name="telemetry">Telemetry reporter.</param>
    /// <param name="time">Clock for the expiry stamp.</param>
    /// <param name="album">The album the caller may already see.</param>
    /// <param name="itemId">The item id text from the route; may be malformed.</param>
    /// <param name="platform">The client's platform hint; set only for a Download tap.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The URL result, or null for a malformed id or an item that is not in this album.</returns>
    internal static async Task<AlbumItemUrlResult?> MintAsync(
        IAlbumItemStore items, IAlbumSasMinter minter, WaTelemetryReporter telemetry, TimeProvider time,
        Album album, string itemId, string? platform, CancellationToken ct)
    {
        if (!Guid.TryParse(itemId, out var id) || id == Guid.Empty) return null;
        var item = await items.FindAsync(album.Id, id, ct);
        if (item is null) return null;

        var url = minter.MintAlbumFile(album.Id, item.Id, $"attachment;filename*=UTF-8''{Uri.EscapeDataString(item.OriginalName)}");
        if (platform is not null)
        {
            telemetry.AlbumDownload(album.Id, NormalizePlatform(platform));
        }
        else
        {
            var isVideo = (item.ContentType ?? string.Empty).StartsWith("video/", StringComparison.OrdinalIgnoreCase);
            telemetry.AlbumItemViewed(album.Id, isVideo);
        }

        return new AlbumItemUrlResult(false, url, time.GetUtcNow().AddMinutes(TtlMinutes));
    }

    /// <summary>Maps the client's platform hint to the closed set ios, android or other (US-037-03).</summary>
    private static string NormalizePlatform(string platform) =>
        string.Equals(platform, "ios", StringComparison.OrdinalIgnoreCase) ? "ios"
        : string.Equals(platform, "android", StringComparison.OrdinalIgnoreCase) ? "android"
        : "other";
}
