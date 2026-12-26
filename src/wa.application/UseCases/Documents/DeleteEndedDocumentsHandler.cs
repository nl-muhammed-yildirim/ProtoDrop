using Microsoft.Extensions.Logging;
using wa.application.Blob;
using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>
/// T-033-01-02 (D-40, TA-6.1): f-document-retention. Deletes every document that ended at least <see cref="DocumentRetention.Days"/> days ago.
/// Per document the files go first and the rows second, because the rows hold the file paths; a failed document is retried the next night.
/// </summary>
/// <param name="store">Claims the window, finds due documents and deletes their rows.</param>
/// <param name="blobStore">Deletes the files; a missing blob is not an error.</param>
/// <param name="logger">Logger for diagnostics (document ids only).</param>
public sealed partial class DeleteEndedDocumentsHandler(IDocumentRetentionStore store, IBlobStore blobStore, ILogger<DeleteEndedDocumentsHandler> logger)
{
    private const int BatchSize = 50;
    private const int MaxFailures = 50; // storage or SQL is down: stop, the next night retries

    private readonly IDocumentRetentionStore _store = store;
    private readonly IBlobStore _blobStore = blobStore;
    private readonly ILogger<DeleteEndedDocumentsHandler> _logger = logger;

    /// <summary>Returns the number of documents deleted (0 when the claim was lost or nothing is due).</summary>
    /// <param name="nowUtc">Current UTC time; defines the claim window and the retention cutoff.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The number of documents deleted.</returns>
    public async Task<int> RunAsync(DateTime nowUtc, CancellationToken ct)
    {
        var windowStart = TruncateToHour(nowUtc);
        if (!await _store.TryClaimAsync(windowStart, nowUtc.AddMinutes(30), ct))
            return 0;

        try
        {
            var cutoff = DocumentRetention.CutoffUtc(nowUtc);
            var failed = new HashSet<Guid>();
            var deleted = 0;
            while (failed.Count < MaxFailures)
            {
                var due = await _store.GetDueAsync(cutoff, failed, BatchSize, ct);
                if (due.Count == 0) break;
                foreach (var id in due)
                {
                    try
                    {
                        foreach (var path in await _store.GetFilePathsAsync(id, ct))
                            await _blobStore.DeleteAsync(path, ct);
                        await DeleteFinalFilesAsync(id, ct);
                        if (await _store.DeleteRowsAsync(id, nowUtc, ct)) deleted++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        failed.Add(id);
                        LogDeleteFailed(_logger, ex, id);
                        continue;
                    }

                    try
                    {
                        await DeleteFinalFilesAsync(id, ct); // a poll may have recreated them before the commit
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        LogCleanupFailed(_logger, ex, id);
                    }
                }
            }

            return deleted;
        }
        finally
        {
            await _store.CompleteClaimAsync(windowStart, ct);
        }
    }

    // final.pdf goes last: while it exists the worker returns early and cannot start a merge.
    private async Task DeleteFinalFilesAsync(Guid documentId, CancellationToken ct)
    {
        await _blobStore.DeleteAsync(BlobPaths.DocumentFinalFailedMarker(documentId), ct);
        await _blobStore.DeleteAsync(BlobPaths.DocumentFinal(documentId), ct);
    }

    private static DateTime TruncateToHour(DateTime utc) =>
        new(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-document-retention: delete failed for document {DocumentId}, retried next run")]
    private static partial void LogDeleteFailed(ILogger logger, Exception exception, Guid documentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "f-document-retention: final file clean-up failed for deleted document {DocumentId}")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception, Guid documentId);
}
