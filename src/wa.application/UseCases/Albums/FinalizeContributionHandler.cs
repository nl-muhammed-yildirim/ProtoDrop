using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-01 (FR-036-1/2/5, TA-4.2 #43): re-checks the right to add and the limits, copies the staged blobs server-side into the <c>albums</c> container,
/// stores one <see cref="AlbumItem"/> per file in one transaction (which re-checks link, album status and cap under a lock), publishes
/// <c>album.item_added</c> per item and emits <c>album_uploaded</c>. Any content type is accepted (EC-036-1); equal names become separate items (EC-036-2).
/// The owner quota is re-checked under the owner lock and wins over the cap (US-034-03).
/// Item ids are new, not the draft's file ids: a repeated finalize would otherwise reuse a live blob path and its cleanup would delete it.
/// </summary>
/// <param name="store">Persistence port.</param>
/// <param name="tokens">Token reader.</param>
/// <param name="ownerLimits">Resolves the owner's plan limits.</param>
/// <param name="transfers">Source of the owner's storage meter.</param>
/// <param name="blobStore">Blob store used to copy staged blobs into the album.</param>
/// <param name="thumbWriter">Writer that stores a checked thumbnail with its sniffed Content-Type (US-036-02).</param>
/// <param name="events">Publishes the <c>album.item_added</c> events.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
/// <param name="logger">Logger for the best-effort cleanup of copied blobs when a finalize fails.</param>
public sealed partial class FinalizeContributionHandler(
    IAlbumContributionStore store,
    ContributorLinkTokens tokens,
    IOwnerPlanLimits ownerLimits,
    ITransferStore transfers,
    IBlobStore blobStore,
    IBlobContentWriter thumbWriter,
    IEventPublisher events,
    WaTelemetryReporter telemetry,
    TimeProvider time,
    ILogger<FinalizeContributionHandler> logger) : IRequestHandler<FinalizeContributionCommand, FinalizeContributionResult>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly ContributorLinkTokens _tokens = tokens;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;
    private readonly ITransferStore _transfers = transfers;
    private readonly IBlobStore _blobStore = blobStore;
    private readonly IBlobContentWriter _thumbWriter = thumbWriter;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;
    private readonly ILogger<FinalizeContributionHandler> _logger = logger;

    /// <inheritdoc />
    /// <exception cref="AlbumValidationException">No files, or the contributor name is too long.</exception>
    /// <exception cref="AlbumContributionException">Not allowed to add, or the album is full.</exception>
    /// <exception cref="TransferSizeExceededException">The declared files exceed the owner's plan limits.</exception>
    /// <exception cref="StorageQuotaExceededException">The owner's storage quota would be passed.</exception>
    /// <exception cref="BlobSizeMismatchException">A staged blob does not have its declared size.</exception>
    public async Task<FinalizeContributionResult> Handle(FinalizeContributionCommand request, CancellationToken cancellationToken)
    {
        var access = await AlbumContributionAccess.ForUploadAsync(
            _store, _tokens, request.AlbumId, request.ContributorToken, request.UserId, _time.GetUtcNow().UtcDateTime, cancellationToken);
        var album = access.Album;
        if (request.Files.Count == 0) throw AlbumValidationException.ForFilesRequired();

        var name = access.Token is null ? null : request.ContributorName?.Trim();
        if (string.IsNullOrEmpty(name)) name = null;
        if (name?.Length > ContributorToken.NameMaxLength) throw AlbumValidationException.ForContributorNameTooLong();

        var limits = await AlbumUploadLimits.EnsureFitsAsync(
            album, request.Files.Select(f => f.SizeBytes).ToList(), _ownerLimits, _transfers, _store, cancellationToken);

        // Blob copy FIRST. The albums container has no lifecycle rule, so any failure from the first copy up to the save deletes what was copied.
        var stopwatch = Stopwatch.StartNew();
        var copiedPaths = new List<string>();
        var thumbPaths = new List<string>(); // thumbnails are not BlobRefs (no cap or quota effect, D-39); kept apart so Rows never sees them
        var itemIds = new List<Guid>(request.Files.Count);
        AlbumSaveOutcome outcome;
        try
        {
            foreach (var file in request.Files)
            {
                var itemId = Guid.NewGuid();
                var path = BlobPaths.AlbumFile(album.Id, itemId);
                itemIds.Add(itemId);
                copiedPaths.Add(path); // tracked before the copy: a half-finished copy is cleaned up too

                await _blobStore.CopyAsync(BlobPaths.StagingFile(request.DraftId, file.FileId), path, cancellationToken);
                var actualSize = await _blobStore.GetSizeAsync(path, cancellationToken);
                if (actualSize != file.SizeBytes)
                    throw new BlobSizeMismatchException(file.Name, file.SizeBytes, actualSize);

                if (request.Thumbs is not null && request.Thumbs.TryGetValue(file.FileId, out var thumbFileId))
                {
                    var thumbPath = BlobPaths.AlbumThumb(album.Id, itemId);
                    thumbPaths.Add(thumbPath); // tracked before the write, so a later failure deletes it
                    await AlbumThumbnails.TryStoreAsync(
                        _blobStore, _thumbWriter, BlobPaths.StagingFile(request.DraftId, thumbFileId), thumbPath, album.Id, _logger, cancellationToken);
                }
            }

            stopwatch.Stop();
            var savedAt = _time.GetUtcNow().UtcDateTime;
            outcome = await _store.SaveItemsAsync(Rows(request, access, name, itemIds, copiedPaths, savedAt, limits.StorageQuota), savedAt, cancellationToken);
        }
        catch
        {
            await DeleteCopiedAsync(copiedPaths.Concat(thumbPaths).ToList());
            throw;
        }

        if (outcome != AlbumSaveOutcome.Saved)
        {
            await DeleteCopiedAsync(copiedPaths.Concat(thumbPaths).ToList());
            if (outcome == AlbumSaveOutcome.StorageFull)
            {
                var used = await _transfers.GetActiveStorageBytesAsync(album.OwnerAppUserId, cancellationToken);
                throw new StorageQuotaExceededException(used, request.Files.Sum(f => f.SizeBytes), limits.StorageQuota);
            }

            throw outcome switch
            {
                AlbumSaveOutcome.LinkUpdated => AlbumContributionException.For(AlbumContributionReason.LinkUpdated),
                AlbumSaveOutcome.Closed => AlbumContributionException.For(AlbumContributionReason.Closed),
                AlbumSaveOutcome.Full when album.MaxSizeBytes is { } cap => AlbumContributionException.ForFull(cap),
                AlbumSaveOutcome.Full => AlbumContributionException.For(AlbumContributionReason.Full),
                _ => AlbumContributionException.For(AlbumContributionReason.NotFound)
            };
        }

        var now = _time.GetUtcNow().UtcDateTime;
        var correlationId = AlbumCorrelation.Current();
        foreach (var itemId in itemIds)
        {
            // The contributor is the link row id (null for the owner), never the typed name (TA-9.4).
            await _events.PublishAsync(new EventEnvelope
            {
                EventId = Guid.NewGuid(),
                Type = EventType.AlbumItemAdded,
                Version = 1,
                OccurredAtUtc = now,
                CorrelationId = correlationId,
                PartitionKey = album.Id.ToString("n"),
                Payload = new { albumId = album.Id, fileId = itemId, contributor = access.Token?.Id }
            }, cancellationToken);
        }

        _telemetry.AlbumUploaded(request.Files.Sum(f => f.SizeBytes), stopwatch.ElapsedMilliseconds, request.Files.Sum(f => f.Retries));

        return new FinalizeContributionResult(itemIds);
    }

    private static AlbumItemsToSave Rows(
        FinalizeContributionCommand request, AlbumAccess access, string? name, List<Guid> itemIds, List<string> paths, DateTime now, long storageQuota)
    {
        var blobs = new List<BlobRef>(request.Files.Count);
        var items = new List<AlbumItem>(request.Files.Count);
        for (var i = 0; i < request.Files.Count; i++)
        {
            var file = request.Files[i];
            var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = paths[i], SizeBytes = file.SizeBytes, RefCount = 1, CreatedAtUtc = now };
            blobs.Add(blob);
            items.Add(new AlbumItem
            {
                Id = itemIds[i],
                AlbumId = access.Album.Id,
                BlobRefId = blob.Id,
                OriginalName = file.Name,
                SizeBytes = file.SizeBytes,
                ContentType = file.ContentType,
                ContributorName = name,
                CreatedAtUtc = now
            });
        }

        return new AlbumItemsToSave(access.Album.Id, access.Token?.Id, name, blobs, items, storageQuota);
    }

    /// <summary>Best-effort delete of blobs copied by a finalize that failed; a delete failure is logged and swallowed so the original error surfaces.</summary>
    /// <param name="paths">Album blob paths copied so far.</param>
    /// <returns>A task that completes when every delete was attempted.</returns>
    private async Task DeleteCopiedAsync(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                await _blobStore.DeleteAsync(path, CancellationToken.None);
            }
            catch (Exception ex)
            {
                LogCleanupFailed(_logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete a copied album blob after a failed finalize")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception);
}
