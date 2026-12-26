using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.UseCases.Documents;
using wa.domain.Correlation;

namespace wa.workers;

/// <summary>
/// T-033-01-02 (D-40, TA-6.2): f-document-retention Azure Function — nightly 03:00 UTC, concurrency 1.
/// Claims its window via JobRun (TA-6.1); deletes documents that ended 90 days ago. The signed HTTP trigger lets E2E/QA run a pass on demand.
/// </summary>
/// <param name="handler">Handler that deletes ended documents with their rows and files.</param>
/// <param name="logger">Logger for the job run (carries the generated correlation ids).</param>
/// <param name="config">Configuration source for the <c>Wa:Jobs:SignKey</c> that guards the HTTP trigger.</param>
/// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
public partial class DocumentRetentionFunction(
    DeleteEndedDocumentsHandler handler,
    ILogger<DocumentRetentionFunction> logger,
    IConfiguration config,
    TimeProvider timeProvider)
{
    private readonly DeleteEndedDocumentsHandler _handler = handler;
    private readonly ILogger<DocumentRetentionFunction> _logger = logger;
    private readonly IConfiguration _config = config;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <summary>Timer entry point (nightly at 03:00 UTC): runs one retention pass under a freshly generated traceparent.</summary>
    /// <param name="context">Function invocation context.</param>
    /// <param name="trigger">Timer trigger metadata (schedule status); not used.</param>
    [Function("DocumentRetention")]
    public async Task Run(
        FunctionContext context,
        [TimerTrigger("0 0 3 * * *")] TimerTriggerAttribute trigger)
    {
        // Timer-triggered — no inbound header, so always generate a fresh valid traceparent (EC-056-1).
        var tp = W3CTraceParser.New();
        using var scope = _logger.BeginScope(new Dictionary<string, object?> { ["CorrelationId"] = tp.CorrelationId, ["TraceParent"] = tp.ToHeader() });

        try
        {
            var count = await _handler.RunAsync(_timeProvider.GetUtcNow().UtcDateTime, context.CancellationToken);
            LogCompleted(_logger, count);
        }
        catch (Exception ex)
        {
            LogFailed(_logger, ex);
            throw; // JobRun claim prevents double-processing on retry.
        }
    }

    /// <summary>HTTP trigger for E2E manual invocation (outside the 03:00 timer).</summary>
    /// <param name="context">Function invocation context; supplies the cancellation token.</param>
    /// <param name="req">The HTTP request; it must carry the <c>x-job-sign</c> header.</param>
    /// <returns>200 with the number of documents deleted, or a 401 problem when the signature is missing or wrong.</returns>
    [Function("DocumentRetentionHttp")]
    public async Task<HttpResponseData> RunHttp(
        FunctionContext context,
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "jobs/document-retention")] HttpRequestData req)
    {
        if (!JobAuth.Verify(_config, req))
            return JobAuth.CreateProblem(req, 401, "Unauthenticated", "Invalid or missing signature.");

        var count = await _handler.RunAsync(_timeProvider.GetUtcNow().UtcDateTime, context.CancellationToken);
        return JobAuth.CreateSuccess(req, new { deleted = count });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "f-document-retention completed: {Count} documents deleted")]
    private static partial void LogCompleted(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-document-retention failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
