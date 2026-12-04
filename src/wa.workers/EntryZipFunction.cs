using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain.Correlation;
using wa.domain.Errors;
using wa.domain.Telemetry;

namespace wa.workers;

/// <summary>
/// US-027-02: the second f-zip HTTP trigger — generates the zip of one collection entry's files (TA-6.6, owner-plan cap),
/// streamed to blob storage with the same <see cref="ZipBlobWriter"/> as the transfer zip.
/// </summary>
/// <param name="blobStore">Blob store that holds the entry files and receives the zip.</param>
/// <param name="source">Source of the entry's owner plan and file list.</param>
/// <param name="limits">Provider of the owner plan's limits, including the zip size cap.</param>
/// <param name="telemetry">Reporter for the <c>zip_generated</c> and <c>zip_failed</c> events.</param>
/// <param name="config">Configuration source for the <c>x-zip-sign</c> key.</param>
/// <param name="logger">Logger for the run (carries the correlation ids).</param>
public partial class EntryZipFunction(
    IBlobStore blobStore,
    ICollectionEntryZipSource source,
    ILimitsProvider limits,
    WaTelemetryReporter telemetry,
    IConfiguration config,
    ILogger<EntryZipFunction> logger)
{
    private readonly IBlobStore _blobStore = blobStore;
    private readonly ICollectionEntryZipSource _source = source;
    private readonly ILimitsProvider _limits = limits;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly IConfiguration _config = config;
    private readonly ILogger<EntryZipFunction> _logger = logger;

    /// <summary>HTTP entry point <c>POST api/zip/collections/{collectionId}/entries/{entryId}</c>: builds the zip of one entry, streaming it to blob storage. Requires a valid <c>x-zip-sign</c> header; an existing zip is reused.</summary>
    /// <param name="context">Function invocation context.</param>
    /// <param name="req">The HTTP request, which carries the <c>x-zip-sign</c> and optional <c>traceparent</c> headers.</param>
    /// <param name="collectionId">Route value: id of the collection.</param>
    /// <param name="entryId">Route value: id of the entry to zip.</param>
    /// <returns>An empty 200 response once the zip exists, or a problem response for a bad signature, unknown or empty entry, exceeded zip limit or failure.</returns>
    [Function("ZipEntry")]
    public async Task<HttpResponseData> Run(
        FunctionContext context,
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = ZipHandOff.EntryRoute)] HttpRequestData req, string collectionId, string entryId)
    {
        var tp = W3CTraceParser.Parse(req.Headers.TryGetValues("traceparent", out var tpValues) ? tpValues.FirstOrDefault() : null)
            ?? W3CTraceParser.New();
        using var scope = _logger.BeginScope(new Dictionary<string, object?> { ["CorrelationId"] = tp.CorrelationId, ["TraceParent"] = tp.ToHeader() });

        var expectedSign = _config["Wa:Zip:SignKey"];
        req.Headers.TryGetValues("x-zip-sign", out var signValues);
        if (expectedSign is null || signValues is null || !ZipFunction.VerifySignature(true, string.Join(",", signValues), expectedSign))
            return ZipFunction.CreateProblemResponse(req, 401, ProblemCodes.Unauthenticated, "Invalid or missing signature.");

        if (!Guid.TryParse(collectionId, out var cid) || !Guid.TryParse(entryId, out var eid))
            return ZipFunction.CreateProblemResponse(req, 404, ProblemCodes.NotFound, "Entry not found.");

        var src = await _source.GetAsync(cid, eid, default);
        if (src is null || src.Files.Count == 0)
            return ZipFunction.CreateProblemResponse(req, 404, ProblemCodes.NotFound, "Entry not found.");

        // TA-6.6 #5: the cap of the collection owner's plan, not the guest plan.
        var planLimits = await _limits.Resolve(src.OwnerPlanCode ?? ILimitsProvider.GuestPlanCode, default);
        var totalSize = src.Files.Sum(f => f.SizeBytes);
        if (totalSize > planLimits.MaxZipSize)
            return ZipFunction.CreateProblemResponse(req, 413, ProblemCodes.TransferSizeExceeded, "Entry size exceeds limit.");

        var zipPath = BlobPaths.CollectionEntryZip(cid, eid);
        if (await _blobStore.ExistsAsync(zipPath, default))
            return req.CreateResponse(HttpStatusCode.OK);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var sources = src.Files.Select(f => new ZipBlobSource(BlobPaths.CollectionEntryFile(cid, eid, f.FileId), f.Name)).ToList();
            await ZipBlobWriter.WriteAsync(_blobStore, zipPath, sources, _logger, default);

            stopwatch.Stop();
            _telemetry.ZipGenerated(totalSize, stopwatch.ElapsedMilliseconds);
            return req.CreateResponse(HttpStatusCode.OK);
        }
        catch (Exception ex)
        {
            LogZipGenerationFailed(_logger, ex, eid);
            _telemetry.LogEvent(TelemetryEvents.ZipFailed);

            try
            {
                await _blobStore.DeleteAsync(zipPath, default);
            }
            catch (Exception deleteEx)
            {
                LogPartialZipDeleteFailed(_logger, deleteEx, eid);
            }

            return ZipFunction.CreateProblemResponse(req, 500, ProblemCodes.Internal, "Failed to generate zip.");
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to generate zip for entry {EntryId}")]
    private static partial void LogZipGenerationFailed(ILogger logger, Exception exception, Guid entryId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete partial zip for entry {EntryId}")]
    private static partial void LogPartialZipDeleteFailed(ILogger logger, Exception exception, Guid entryId);
}
