using System.IO.Compression;
using Microsoft.Extensions.Logging;
using wa.application.Ports;

namespace wa.workers;

/// <summary>
/// The streaming zip core shared by both f-zip triggers (transfer zip, T-004-01; collection entry zip, US-027-02): a temp file,
/// one entry per source in order with <see cref="ZipFunction.DeduplicateName"/> names, then an upload of the finished zip.
/// </summary>
public static partial class ZipBlobWriter
{
    private const int CopyBufferBytes = 4 * 1024 * 1024;

    /// <summary>Builds a zip of <paramref name="sources"/> in a temp file and uploads it to <paramref name="zipPath"/>. Exceptions propagate; the temp file is always removed.</summary>
    /// <param name="blobStore">Blob store that holds the sources and receives the zip.</param>
    /// <param name="zipPath">Canonical blob path of the zip to write.</param>
    /// <param name="sources">The files to zip, in entry order.</param>
    /// <param name="logger">Logger for the temp-file cleanup warning.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the zip is uploaded.</returns>
    public static async Task WriteAsync(IBlobStore blobStore, string zipPath, IReadOnlyList<ZipBlobSource> sources, ILogger logger, CancellationToken ct)
    {
        string? tempPath = null;
        try
        {
            tempPath = Path.GetTempFileName();
            using (var stream = new FileStream(tempPath, FileMode.Open, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                var usedNames = new HashSet<string>(StringComparer.Ordinal);

                foreach (var source in sources)
                {
                    using var fileStream = await blobStore.DownloadAsync(source.BlobPath, ct);

                    var entryName = ZipFunction.DeduplicateName(source.Name, usedNames);
                    var entry = zip.CreateEntry(entryName);

                    using var entryStream = entry.Open();
                    await fileStream.CopyToAsync(entryStream, CopyBufferBytes, ct);
                }
            }

            using var uploadStream = new FileStream(tempPath, FileMode.Open);
            await blobStore.UploadAsync(zipPath, uploadStream, ct);
        }
        finally
        {
            if (tempPath is not null && File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (Exception ex)
                {
                    LogTempFileDeleteFailed(logger, ex, tempPath);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete temp file {TempPath}")]
    private static partial void LogTempFileDeleteFailed(ILogger logger, Exception exception, string tempPath);
}
