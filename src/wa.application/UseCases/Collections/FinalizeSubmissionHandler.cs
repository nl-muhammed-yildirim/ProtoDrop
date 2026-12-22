using System.Diagnostics;
using System.Net.Mail;
using MediatR;
using Microsoft.Extensions.Logging;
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
/// D-37: a collection that holds <see cref="Collection.MaxEntries"/> entries refuses the finalize with <see cref="CollectionFullException"/> (early check, then again under a lock at save); copied blobs are deleted.
/// D-37: the owner's STORAGE_QUOTA is checked on the shared meter before any blob is copied.
/// US-026-02 (FR-026-1/4, EC-026-1/5): a required name or email that is missing, and any email that is not a valid address, is refused before a blob moves.
/// A name that is not given is stored as null (shown as "Anonymous" at render); an entry without an email publishes <c>senderEmail: null</c>, so no contributor email is sent.
/// </summary>
/// <param name="store">Persistence port for submissions.</param>
/// <param name="ownerLimits">Resolves the collection owner's plan limits.</param>
/// <param name="transfers">Source of the owner's storage meter (transfers and collection files, D-37).</param>
/// <param name="blobStore">Blob store used to copy staged blobs into the entry.</param>
/// <param name="events">Publishes the <c>collection.entry.created</c> event.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
/// <param name="logger">Logger for the best-effort cleanup of copied blobs when a finalize fails.</param>
public sealed partial class FinalizeSubmissionHandler(
    ISubmissionStore store,
    IOwnerPlanLimits ownerLimits,
    ITransferStore transfers,
    IBlobStore blobStore,
    IEventPublisher events,
    WaTelemetryReporter telemetry,
    TimeProvider time,
    ILogger<FinalizeSubmissionHandler> logger) : IRequestHandler<FinalizeSubmissionCommand, FinalizeSubmissionResult?>
{
    private readonly ISubmissionStore _store = store;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;
    private readonly ITransferStore _transfers = transfers;
    private readonly IBlobStore _blobStore = blobStore;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;
    private readonly ILogger<FinalizeSubmissionHandler> _logger = logger;

    /// <inheritdoc />
    /// <exception cref="CollectionValidationException">The collection requires files and none were sent, a required sender field is missing, a sender field is too long, or the email is not a valid address.</exception>
    /// <exception cref="TransferSizeExceededException">The declared files exceed the owner's plan limits.</exception>
    /// <exception cref="StorageQuotaExceededException">The files would take the owner's storage past STORAGE_QUOTA (D-37).</exception>
    /// <exception cref="BlobSizeMismatchException">A staged blob does not have its declared size.</exception>
    public async Task<FinalizeSubmissionResult?> Handle(FinalizeSubmissionCommand request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;

        var target = await _store.FindTargetAsync(request.LinkId, cancellationToken);
        if (target is null) return null;
        var collection = target.Collection;
        if (await _store.CountEntriesAsync(collection.Id, cancellationToken) >= Collection.MaxEntries) throw new CollectionFullException(); // D-37: early refusal, before any blob copy

        if (request.Files.Count == 0 && collection.RequireFiles) throw CollectionValidationException.ForFilesRequired();

        var senderName = NormalizeText(request.SenderName);
        if (senderName is null && collection.RequireName) throw CollectionValidationException.ForSenderNameRequired();
        if (senderName is not null && senderName.Length > CollectionEntry.SenderNameMaxLength)
            throw CollectionValidationException.ForSenderNameTooLong();
        var senderEmail = NormalizeText(request.SenderEmail)?.ToLowerInvariant();
        if (senderEmail is null && collection.RequireEmail) throw CollectionValidationException.ForSenderEmailRequired();
        if (senderEmail is not null && senderEmail.Length > CollectionEntry.SenderEmailMaxLength)
            throw CollectionValidationException.ForSenderEmailTooLong();
        if (senderEmail is not null && !IsValidEmail(senderEmail)) throw CollectionValidationException.ForSenderEmailInvalid();

        // The draft is stateless, so the declared sizes are re-checked here against the owner's plan (FR-026-4) before any blob moves.
        var limits = await _ownerLimits.ForOwnerAsync(collection.OwnerAppUserId, cancellationToken);
        var violation = SubmissionSize.Violation(request.Files.Select(f => f.SizeBytes).ToList(), limits);
        if (violation is not null) throw violation;

        var entryId = Guid.NewGuid();
        var totalBytes = request.Files.Sum(f => f.SizeBytes);
        var totalRetries = request.Files.Sum(f => f.Retries);

        // D-37: collection files count toward the owner's STORAGE_QUOTA, on the same meter as transfers (strict: exactly at quota passes). Before any blob moves.
        var usedBytes = await _transfers.GetActiveStorageBytesAsync(collection.OwnerAppUserId, cancellationToken);
        if (usedBytes + totalBytes > limits.StorageQuota)
            throw new StorageQuotaExceededException(usedBytes, totalBytes, limits.StorageQuota);

        // Blob copy FIRST (before any DB writes): staging -> collections. A missing blob fails the finalize with no DB side effects.
        // The collections container has no lifecycle rule, so copies of a failed finalize would stay forever: any failure from the first
        // copy up to the save deletes what was copied (best effort), then rethrows.
        var stopwatch = Stopwatch.StartNew();
        var copiedPaths = new List<string>();
        var closed = false;
        try
        {
            foreach (var file in request.Files)
            {
                var entryPath = BlobPaths.CollectionEntryFile(collection.Id, entryId, file.FileId);
                copiedPaths.Add(entryPath); // tracked before the copy: a half-finished copy is cleaned up too

                // Server-side copy — no bytes pass through this process; the size check reads metadata only (±0 tolerance, as for transfers).
                await _blobStore.CopyAsync(BlobPaths.StagingFile(request.DraftId, file.FileId), entryPath, cancellationToken);
                var actualSize = await _blobStore.GetSizeAsync(entryPath, cancellationToken);
                if (actualSize != file.SizeBytes)
                    throw new BlobSizeMismatchException(file.Name, file.SizeBytes, actualSize);
            }

            // EC-026-2 / EC-028-3: the copy can take long; re-read the status so a collection the timer closed meanwhile stores the entry as Declined.
            var current = await _store.FindTargetAsync(request.LinkId, cancellationToken);
            closed = (current?.Collection ?? collection).Status == CollectionStatus.Closed;
        }
        catch
        {
            await DeleteCopiedAsync(copiedPaths);
            throw;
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
            // EC-026-2 / EC-028-3: closed before this entry is stored (draft, copy) — the files are kept, marked Declined.
            Status = closed ? CollectionEntryStatus.Declined : CollectionEntryStatus.Received,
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

        bool saved;
        try
        {
            saved = await _store.SaveEntryAsync(entry, blobRefs, fileItems, Collection.MaxEntries, cancellationToken);
        }
        catch
        {
            await DeleteCopiedAsync(copiedPaths);
            throw;
        }

        if (!saved) // D-37: lost the race for the last slot — the store wrote nothing
        {
            await DeleteCopiedAsync(copiedPaths);
            throw new CollectionFullException();
        }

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

        return new FinalizeSubmissionResult(entry.Id, entry.Status, entry.FileCount, entry.SizeBytes, target.CollectorName);
    }

    /// <summary>Best-effort delete of blobs copied by a finalize that failed; a delete failure is logged and swallowed so the original error surfaces.</summary>
    /// <param name="paths">Entry blob paths copied so far.</param>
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete a copied collection blob after a failed finalize")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception);

    /// <summary>Trims a contributor-typed value; a blank value becomes null.</summary>
    /// <param name="raw">The value as typed; may be null.</param>
    /// <returns>The trimmed text, or null when nothing is left.</returns>
    private static string? NormalizeText(string? raw)
    {
        var trimmed = raw?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>EC-026-5: the same MailAddress rule as signup (no regex); the parsed address must equal the input, so the display-name form is refused.</summary>
    /// <param name="email">Trimmed, lower-cased address.</param>
    /// <returns>True when <paramref name="email"/> is a bare, valid address.</returns>
    private static bool IsValidEmail(string email)
    {
        try
        {
            return new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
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
