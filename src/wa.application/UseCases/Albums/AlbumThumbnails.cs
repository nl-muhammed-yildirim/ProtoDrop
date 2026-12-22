using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.UseCases.Auth;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-02 (D-39): stores the thumbnail the uploader's browser made. The client is not trusted: the staged blob is read with a bound,
/// its type comes from magic bytes (PNG, JPEG or WebP; SVG is refused because it can carry script) and exactly the checked bytes are written.
/// A bad or missing thumbnail is skipped and never blocks the original.
/// </summary>
internal static partial class AlbumThumbnails
{
    private const int ReadChunk = 8192;
    private const int SniffBytes = 1024;

    /// <summary>Checks and stores one staged thumbnail. Never throws except when cancelled.</summary>
    /// <param name="blobStore">Blob store that holds the staged thumbnail.</param>
    /// <param name="writer">Writer that stores the checked bytes with the sniffed Content-Type.</param>
    /// <param name="source">Staging path of the thumbnail.</param>
    /// <param name="destination">Album path the thumbnail is written to.</param>
    /// <param name="albumId">Album the thumbnail belongs to; logged so a skip can be traced (not PII).</param>
    /// <param name="logger">Logger; carries the album id and a reason, no file name (TA-9.4).</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when the thumbnail was written.</returns>
    public static async Task<bool> TryStoreAsync(
        IBlobStore blobStore, IBlobContentWriter writer, string source, string destination, Guid albumId, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            byte[] bytes;
            await using (var stream = await blobStore.DownloadAsync(source, cancellationToken))
                bytes = await ReadBoundedAsync(stream, AlbumItem.ThumbMaxBytes, cancellationToken);

            if (bytes.Length > AlbumItem.ThumbMaxBytes)
            {
                LogSkipped(logger, albumId, "too large");
                return false;
            }

            var type = LogoContentSniffer.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, SniffBytes)));
            if (type is null or LogoImageType.Svg)
            {
                LogSkipped(logger, albumId, "type not allowed");
                return false;
            }

            using var content = new MemoryStream(bytes, writable: false);
            await writer.UploadAsync(destination, content, LogoContentSniffer.ContentTypeOf(type.Value), cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var reason = ex.GetType().Name;
            LogSkipped(logger, albumId, reason);
            return false;
        }
    }

    /// <summary>Reads at most limit + 1 bytes: an oversize blob is detected without buffering it.</summary>
    private static async Task<byte[]> ReadBoundedAsync(Stream source, long limit, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var chunk = new byte[ReadChunk];
        while (ms.Length <= limit)
        {
            var want = (int)Math.Min(chunk.Length, limit + 1 - ms.Length);
            var read = await source.ReadAsync(chunk.AsMemory(0, want), ct);
            if (read == 0)
                break;
            ms.Write(chunk, 0, read);
        }

        return ms.ToArray();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Album thumbnail skipped: {Reason} (album {AlbumId})")]
    private static partial void LogSkipped(ILogger logger, Guid albumId, string reason);
}
