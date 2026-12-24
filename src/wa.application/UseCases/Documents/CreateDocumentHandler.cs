using System.Text;
using MediatR;
using Microsoft.Extensions.Logging;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Telemetry;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-030-01 (FR-030-1/2/5, AC-030-1/5, EC-030-1/3/5): sends a PDF for signature. Order: plan gate, title, file and size checks, signer list,
/// PDF content check of the staged blob, LinkId mint (one retry), server-side copy into the <c>documents</c> container, one save of the
/// document + blob reference + signers, then <c>document.created</c> and <c>document_sent</c>. Any failure after the copy deletes the copy.
/// The status starts as Sending; only the first signer is emailed (by the f-email handler, D-40).
/// </summary>
/// <param name="store">Persistence port.</param>
/// <param name="plan">Plan context of the current request.</param>
/// <param name="blobStore">Blob store used to check and copy the staged PDF.</param>
/// <param name="events">Publishes the <c>document.created</c> event.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
/// <param name="logger">Logger for the best-effort cleanup of the copied blob.</param>
public sealed partial class CreateDocumentHandler(
    IDocumentStore store,
    IPlanContextAccessor plan,
    IBlobStore blobStore,
    IEventPublisher events,
    WaTelemetryReporter telemetry,
    TimeProvider time,
    ILogger<CreateDocumentHandler> logger) : IRequestHandler<CreateDocumentCommand, CreateDocumentResult>
{
    private static readonly byte[] PdfMagic = Encoding.ASCII.GetBytes("%PDF-");

    private readonly IDocumentStore _store = store;
    private readonly IPlanContextAccessor _plan = plan;
    private readonly IBlobStore _blobStore = blobStore;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;
    private readonly ILogger<CreateDocumentHandler> _logger = logger;

    /// <inheritdoc />
    /// <exception cref="DocumentForbiddenException">The plan does not include signing.</exception>
    /// <exception cref="DocumentValidationException">The title, file or signer list is invalid.</exception>
    /// <exception cref="TransferSizeExceededException">The file exceeds the plan's size limits.</exception>
    /// <exception cref="BlobSizeMismatchException">The staged blob does not have its declared size.</exception>
    /// <exception cref="InvalidOperationException">The LinkId collided twice in a row.</exception>
    public async Task<CreateDocumentResult> Handle(CreateDocumentCommand request, CancellationToken cancellationToken)
    {
        var planContext = await _plan.GetAsync(cancellationToken);
        if (!planContext.Features.Sign)
            throw new DocumentForbiddenException();

        var title = CollectionText.NormalizeTitle(request.Title);
        if (title.Length == 0) throw DocumentValidationException.ForTitleRequired();
        if (title.Length > Document.TitleMaxLength) throw DocumentValidationException.ForTitleTooLong();

        if (request.Files.Count != 1) throw DocumentValidationException.ForFileCount();
        var file = request.Files[0];
        if (file.Name is null || !file.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            throw DocumentValidationException.ForNotPdf();
        var violation = SubmissionSize.Violation([file.SizeBytes], planContext.Limits);
        if (violation is not null) throw violation;

        var signers = DocumentSigners.Normalize(request.Signers);
        if (signers.Count > planContext.Limits.MaxEmails)
            throw DocumentValidationException.ForTooManySigners(planContext.Limits.MaxEmails);

        var stagingPath = BlobPaths.StagingFile(request.DraftId, file.FileId);
        await EnsurePdfAsync(stagingPath, cancellationToken);

        // TA-3.2 / TA-9.6: mint; on collision mint once more; a second collision is a 500 (same rule as CreateAlbumHandler).
        var linkId = LinkId.Mint();
        if (await _store.LinkIdExistsAsync(linkId.Value, cancellationToken))
        {
            linkId = LinkId.Mint();
            if (await _store.LinkIdExistsAsync(linkId.Value, cancellationToken))
                throw new InvalidOperationException($"Document LinkId collision after retry: {linkId.Value}");
        }

        var now = _time.GetUtcNow().UtcDateTime;
        var documentId = Guid.NewGuid();
        var path = BlobPaths.DocumentSource(documentId);
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = path, SizeBytes = file.SizeBytes, RefCount = 1, CreatedAtUtc = now };
        var document = new Document
        {
            Id = documentId,
            OwnerAppUserId = request.OwnerAppUserId,
            Title = title,
            LinkId = linkId.Value,
            SourceBlobRefId = blob.Id,
            Status = DocumentStatus.Sending,
            CreatedAtUtc = now
        };
        var recipients = signers
            .Select((address, i) => new DocumentRecipient { Id = Guid.NewGuid(), DocumentId = documentId, Address = address, Order = i + 1, Status = DocumentRecipientStatus.Pending })
            .ToList();

        // Blob copy FIRST; any failure from the copy up to the save deletes what was copied (the documents container has no lifecycle rule).
        try
        {
            await _blobStore.CopyAsync(stagingPath, path, cancellationToken);
            var actualSize = await _blobStore.GetSizeAsync(path, cancellationToken);
            if (actualSize != file.SizeBytes)
                throw new BlobSizeMismatchException(file.Name, file.SizeBytes, actualSize);

            await _store.AddAsync(document, blob, recipients, cancellationToken);
        }
        catch
        {
            await DeleteCopiedAsync(path);
            throw;
        }

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.DocumentCreated,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = AlbumCorrelation.Current(),
            PartitionKey = document.Id.ToString("n"),
            Payload = new { documentId = document.Id, linkId = document.LinkId, signerCount = recipients.Count }
        }, cancellationToken);

        _telemetry.LogEvent(TelemetryEvents.DocumentSent);

        return new CreateDocumentResult(document.Id, document.LinkId, document.Title, document.Status, recipients.Count, document.CreatedAtUtc);
    }

    /// <summary>Requires the staged blob to start with the PDF magic <c>%PDF-</c> (D-40: PDF only).</summary>
    private async Task EnsurePdfAsync(string stagingPath, CancellationToken ct)
    {
        var head = new byte[PdfMagic.Length];
        int read;
        await using (var stream = await _blobStore.DownloadAsync(stagingPath, ct))
            read = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);

        if (read != head.Length || !head.AsSpan().SequenceEqual(PdfMagic))
            throw DocumentValidationException.ForNotPdf();
    }

    private async Task DeleteCopiedAsync(string path)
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete a copied document blob after a failed create")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception);
}
