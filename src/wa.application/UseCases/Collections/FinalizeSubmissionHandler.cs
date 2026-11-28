using System.Diagnostics;
using MediatR;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Correlation;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-026-01 (FR-026-1/2/5/6, TA-4.2 #29): finalizes a submission — re-checks the declared sizes against the owner's plan, copies the staged blobs
/// server-side into the <c>collections</c> container, stores one <see cref="CollectionEntry"/> with its files in one transaction, publishes
/// <c>collection.entry.created</c> and emits <c>collection_submitted</c>. A malformed or unknown link answers null. A collection closed in the meantime
/// still stores the entry, as <see cref="CollectionEntryStatus.Declined"/> (EC-026-2). Every call creates a new entry (AC-026-2); replay safety
/// comes from the API's idempotency middleware.
/// </summary>
/// <param name="store">Persistence port for submissions.</param>
/// <param name="ownerLimits">Resolves the collection owner's plan limits.</param>
/// <param name="blobStore">Blob store used to copy staged blobs into the entry.</param>
/// <param name="events">Publishes the <c>collection.entry.created</c> event.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class FinalizeSubmissionHandler(
    ISubmissionStore store,
    IOwnerPlanLimits ownerLimits,
    IBlobStore blobStore,
    IEventPublisher events,
    WaTelemetryReporter telemetry,
    TimeProvider time) : IRequestHandler<FinalizeSubmissionCommand, FinalizeSubmissionResult?>
{
    private readonly ISubmissionStore _store = store;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;
    private readonly IBlobStore _blobStore = blobStore;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="CollectionValidationException">The collection requires files and none were sent, or a sender field is too long.</exception>
    /// <exception cref="TransferSizeExceededException">The declared files exceed the owner's plan limits.</exception>
    /// <exception cref="BlobSizeMismatchException">A staged blob does not have its declared size.</exception>
    public async Task<FinalizeSubmissionResult?> Handle(FinalizeSubmissionCommand request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;

        var target = await _store.FindTargetAsync(request.LinkId, cancellationToken);
        if (target is null) return null;
        var collection = target.Collection;

        if (request.Files.Count == 0 && collection.RequireFiles) throw CollectionValidationException.ForFilesRequired();

        var senderName = NormalizeText(request.SenderName);
        if (senderName is not null && senderName.Length > CollectionEntry.SenderNameMaxLength)
            throw CollectionValidationException.ForSenderNameTooLong();
        var senderEmail = NormalizeText(request.SenderEmail)?.ToLowerInvariant();
        if (senderEmail is not null && senderEmail.Length > CollectionEntry.SenderEmailMaxLength)
            throw CollectionValidationException.ForSenderEmailTooLong();

        // The draft is stateless, so the declared sizes are re-checked here against the owner's plan (FR-026-4) before any blob moves.
        var limits = await _ownerLimits.ForOwnerAsync(collection.OwnerAppUserId, cancellationToken);
        var violation = SubmissionSize.Violation(request.Files.Select(f => f.SizeBytes).ToList(), limits);
        if (violation is not null) throw violation;

        var entryId = Guid.NewGuid();
        var totalBytes = request.Files.Sum(f => f.SizeBytes);
        var totalRetries = request.Files.Sum(f => f.Retries);

        // Blob copy FIRST (before any DB writes): staging -> collections. A missing blob fails the finalize with no DB side effects.
        var stopwatch = Stopwatch.StartNew();
        foreach (var file in request.Files)
        {
            var entryPath = BlobPaths.CollectionEntryFile(collection.Id, entryId, file.FileId);

            // Server-side copy — no bytes pass through this process; the size check reads metadata only (±0 tolerance, as for transfers).
            await _blobStore.CopyAsync(BlobPaths.StagingFile(request.DraftId, file.FileId), entryPath, cancellationToken);
            var actualSize = await _blobStore.GetSizeAsync(entryPath, cancellationToken);
            if (actualSize != file.SizeBytes)
                throw new BlobSizeMismatchException(file.Name, file.SizeBytes, actualSize);
        }
        stopwatch.Stop();

        var now = _time.GetUtcNow().UtcDateTime;
        var entry = new CollectionEntry
        {
            Id = entryId,
            CollectionId = collection.Id,
            SenderName = senderName,
            SenderEmail = senderEmail,
            SizeBytes = totalBytes,
            FileCount = request.Files.Count,
            // EC-026-2: closed between the draft and this finalize — the files are kept, marked Declined.
            Status = collection.Status == CollectionStatus.Closed ? CollectionEntryStatus.Declined : CollectionEntryStatus.Received,
            CreatedAtUtc = now
        };

        var blobRefs = new List<BlobRef>(request.Files.Count);
        var fileItems = new List<FileItem>(request.Files.Count);
        for (var i = 0; i < request.Files.Count; i++)
        {
            var file = request.Files[i];
            var blobRef = new BlobRef
            {
                Id = Guid.NewGuid(),
                BlobPath = BlobPaths.CollectionEntryFile(collection.Id, entryId, file.FileId),
                SizeBytes = file.SizeBytes,
                RefCount = 1,
                CreatedAtUtc = now
            };
            blobRefs.Add(blobRef);
            fileItems.Add(new FileItem
            {
                Id = file.FileId, // same rule as transfers: FileItem.Id == the draft fileId, so the blob path is derivable from the row.
                TransferId = null,
                CollectionEntryId = entryId,
                BlobRefId = blobRef.Id,
                OriginalName = file.Name,
                SizeBytes = file.SizeBytes,
                ContentType = file.ContentType,
                SortOrder = i
            });
        }

        await _store.SaveEntryAsync(entry, blobRefs, fileItems, cancellationToken);

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.CollectionEntryCreated,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = GetCorrelationGuid(),
            PartitionKey = entry.Id.ToString("n"),
            Payload = new { collectionId = collection.Id, entryId = entry.Id, senderEmail = entry.SenderEmail, sizeBytes = entry.SizeBytes, fileCount = entry.FileCount }
        }, cancellationToken);

        _telemetry.CollectionSubmitted(totalBytes, stopwatch.ElapsedMilliseconds, totalRetries);

        return new FinalizeSubmissionResult(entry.Id, entry.Status, entry.FileCount, entry.SizeBytes, target.OwnerDisplayName);
    }

    /// <summary>Trims a contributor-typed value; a blank value becomes null.</summary>
    /// <param name="raw">The value as typed; may be null.</param>
    /// <returns>The trimmed text, or null when nothing is left.</returns>
    private static string? NormalizeText(string? raw)
    {
        var trimmed = raw?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>Derives the correlation Guid from the W3C trace-id; falls back to a fresh Guid outside a request (same as CreateCollectionHandler).</summary>
    /// <returns>The correlation id for the event envelope.</returns>
    private static Guid GetCorrelationGuid()
    {
        var traceId = CorrelationContext.CurrentRequest?.TraceId;
        if (traceId is not null && traceId.Length == 32)
        {
            var hex = traceId.Replace("-", "");
            if (hex.Length == 32 && hex.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return new Guid(hex);
        }
        return Guid.NewGuid();
    }
}
