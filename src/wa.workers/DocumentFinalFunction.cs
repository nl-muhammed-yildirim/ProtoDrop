using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Documents;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Correlation;
using wa.domain.Errors;

namespace wa.workers;

/// <summary>
/// US-033-01 (F-SGN-004): the third f-zip HTTP trigger — merges every signature and its date stamp into the source PDF and writes
/// <c>documents/{id}/final.pdf</c> (FR-033-1/2). Publishes <c>document.completed</c> after the upload and <c>document.final_failed</c> when a
/// signature is missing or unreadable (EC-033-1). The worker never writes the database, so the sign rows are preserved by construction.
/// </summary>
/// <param name="blobStore">Blob store that holds the source and signatures and receives the final PDF.</param>
/// <param name="ifAbsentWriter">Create-only upload: only the run that creates <c>final.pdf</c> publishes <c>document.completed</c>.</param>
/// <param name="source">Source of the document's status, source path and signers.</param>
/// <param name="composer">Merges the images into the PDF.</param>
/// <param name="events">Publishes the TA-5.3 events.</param>
/// <param name="telemetry">Reporter for <c>document_final_generated</c>.</param>
/// <param name="time">Clock source for the event timestamp.</param>
/// <param name="config">Configuration source for the <c>x-zip-sign</c> key.</param>
/// <param name="logger">Logger for the run (carries the correlation ids).</param>
public partial class DocumentFinalFunction(
    IBlobStore blobStore,
    IBlobIfAbsentWriter ifAbsentWriter,
    IDocumentFinalSource source,
    IFinalPdfComposer composer,
    IEventPublisher events,
    WaTelemetryReporter telemetry,
    TimeProvider time,
    IConfiguration config,
    ILogger<DocumentFinalFunction> logger)
{
    private readonly IBlobStore _blobStore = blobStore;
    private readonly IBlobIfAbsentWriter _ifAbsentWriter = ifAbsentWriter;
    private readonly IDocumentFinalSource _source = source;
    private readonly IFinalPdfComposer _composer = composer;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;
    private readonly IConfiguration _config = config;
    private readonly ILogger<DocumentFinalFunction> _logger = logger;

    /// <summary>HTTP entry point <c>POST api/zip/documents/{documentId}/final</c>: builds the final PDF. Requires a valid <c>x-zip-sign</c> header; an existing file is reused.</summary>
    /// <param name="context">Function invocation context.</param>
    /// <param name="req">The HTTP request, which carries the <c>x-zip-sign</c> and optional <c>traceparent</c> headers.</param>
    /// <param name="documentId">Route value: id of the completed document.</param>
    /// <returns>An empty 200 response once the file exists, or a problem response for a bad signature, unknown or not completed document, or failure.</returns>
    [Function("DocumentFinal")]
    public async Task<HttpResponseData> Run(
        FunctionContext context,
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = ZipHandOff.DocumentFinalRoute)] HttpRequestData req, string documentId)
    {
        var tp = W3CTraceParser.Parse(req.Headers.TryGetValues("traceparent", out var tpValues) ? tpValues.FirstOrDefault() : null)
            ?? W3CTraceParser.New();
        using var scope = _logger.BeginScope(new Dictionary<string, object?> { ["CorrelationId"] = tp.CorrelationId, ["TraceParent"] = tp.ToHeader() });

        var expectedSign = _config["Wa:Zip:SignKey"];
        req.Headers.TryGetValues("x-zip-sign", out var signValues);
        if (expectedSign is null || signValues is null || !ZipFunction.VerifySignature(true, string.Join(",", signValues), expectedSign))
            return ZipFunction.CreateProblemResponse(req, 401, ProblemCodes.Unauthenticated, "Invalid or missing signature.");

        if (!Guid.TryParse(documentId, out var id))
            return ZipFunction.CreateProblemResponse(req, 404, ProblemCodes.NotFound, "Document not found.");

        var src = await _source.GetAsync(id, default);
        if (src is null || src.Status != DocumentStatus.Completed)
            return ZipFunction.CreateProblemResponse(req, 404, ProblemCodes.NotFound, "Document not found.");

        var finalPath = BlobPaths.DocumentFinal(id);
        if (await _blobStore.ExistsAsync(finalPath, default))
            return req.CreateResponse(HttpStatusCode.OK);

        foreach (var signer in src.Signers)
        {
            if (!await _blobStore.ExistsAsync(signer.SigBlobPath, default))
            {
                LogSignatureMissing(_logger, id);
                await PublishFailedAsync(id, DocumentFinalFailure.SigMissing, tp);
                return ZipFunction.CreateProblemResponse(req, 500, ProblemCodes.Internal, "Failed to generate final document.");
            }
        }

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var created = false;
        try
        {
            var inputs = new List<FinalSignatureInput>(src.Signers.Count);
            foreach (var signer in src.Signers)
            {
                await using var image = await _blobStore.DownloadAsync(signer.SigBlobPath, default);
                using var buffer = new MemoryStream();
                await image.CopyToAsync(buffer);
                inputs.Add(new FinalSignatureInput(signer.Order - 1, signer.PageNumber, buffer.ToArray(), signer.SignedAtUtc));
            }

            using var output = new MemoryStream();
            await using (var pdf = await _blobStore.DownloadAsync(src.SourceBlobPath, default))
            {
                await _composer.ComposeAsync(pdf, inputs, output, default);
            }

            output.Position = 0;
            // Create-only: a run that loses the race neither overwrites the winner's file nor publishes a second document.completed.
            if (!await _ifAbsentWriter.TryUploadIfAbsentAsync(finalPath, output, default))
                return req.CreateResponse(HttpStatusCode.OK);
            created = true;

            stopwatch.Stop();
            await _events.PublishAsync(new EventEnvelope
            {
                EventId = Guid.NewGuid(),
                Type = EventType.DocumentCompleted,
                Version = 1,
                OccurredAtUtc = _time.GetUtcNow().UtcDateTime,
                CorrelationId = CorrelationOf(tp),
                PartitionKey = id.ToString("n"),
                Payload = new { documentId = id, finalBlobPath = finalPath }
            }, default);
            _telemetry.DocumentFinalGenerated(id, output.Length, stopwatch.ElapsedMilliseconds);
            return req.CreateResponse(HttpStatusCode.OK);
        }
        catch (FinalPdfComposeException ex)
        {
            LogComposeFailed(_logger, ex, id, ex.Reason);
            await PublishFailedAsync(id, ex.Reason, tp);
            return ZipFunction.CreateProblemResponse(req, 500, ProblemCodes.Internal, "Failed to generate final document.");
        }
        catch (Exception ex)
        {
            LogFinalFailed(_logger, ex, id);
            if (created)
            {
                // Only the file this run created is removed (the completed event was not published), so a retry can publish it.
                try
                {
                    await _blobStore.DeleteAsync(finalPath, default);
                }
                catch (Exception deleteEx)
                {
                    LogPartialDeleteFailed(_logger, deleteEx, id);
                }
            }

            return ZipFunction.CreateProblemResponse(req, 500, ProblemCodes.Internal, "Failed to generate final document.");
        }
    }

    /// <summary>Derives the envelope correlation Guid from the W3C trace-id of the request.</summary>
    private static Guid CorrelationOf(TraceParent tp)
        => tp.TraceId is { Length: 32 } t && t.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ? new Guid(t) : Guid.NewGuid();

    private async Task PublishFailedAsync(Guid id, string reason, TraceParent tp)
    {
        // The tracking page re-fires the trigger on every poll; publish document.final_failed once per document.
        using var marker = new MemoryStream();
        if (!await _ifAbsentWriter.TryUploadIfAbsentAsync(BlobPaths.DocumentFinalFailedMarker(id), marker, default))
            return;

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.DocumentFinalFailed,
            Version = 1,
            OccurredAtUtc = _time.GetUtcNow().UtcDateTime,
            CorrelationId = CorrelationOf(tp),
            PartitionKey = id.ToString("n"),
            Payload = new { documentId = id, reason }
        }, default);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Signature image missing for document {DocumentId}")]
    private static partial void LogSignatureMissing(ILogger logger, Guid documentId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Final document for {DocumentId} failed: {Reason}")]
    private static partial void LogComposeFailed(ILogger logger, Exception exception, Guid documentId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to generate final document for {DocumentId}")]
    private static partial void LogFinalFailed(ILogger logger, Exception exception, Guid documentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete partial final document for {DocumentId}")]
    private static partial void LogPartialDeleteFailed(ILogger logger, Exception exception, Guid documentId);
}
