using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.UseCases.Organizations;
using wa.domain.Correlation;

namespace wa.workers;

/// <summary>
/// US-040-02 (D-42, TA-6.2): f-org-invite-expire Azure Function - every 15 minutes, concurrency 1.
/// Claims its window via JobRun (TA-6.1); closes organization invites older than seven days. The signed HTTP trigger lets E2E/QA run a pass on demand.
/// </summary>
/// <param name="handler">Handler that closes the ended invites.</param>
/// <param name="logger">Logger for the job run (carries the generated correlation ids).</param>
/// <param name="config">Configuration source for the <c>Wa:Jobs:SignKey</c> that guards the HTTP trigger.</param>
/// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
public partial class OrgInviteExpireFunction(
    ExpireOrgInvitesHandler handler,
    ILogger<OrgInviteExpireFunction> logger,
    IConfiguration config,
    TimeProvider timeProvider)
{
    private readonly ExpireOrgInvitesHandler _handler = handler;
    private readonly ILogger<OrgInviteExpireFunction> _logger = logger;
    private readonly IConfiguration _config = config;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <summary>Timer entry point (every 15 minutes): runs one expiry pass under a freshly generated traceparent.</summary>
    /// <param name="context">Function invocation context.</param>
    /// <param name="trigger">Timer trigger metadata (schedule status); not used.</param>
    [Function("OrgInviteExpire")]
    public async Task Run(
        FunctionContext context,
        [TimerTrigger("0 */15 * * * *")] TimerTriggerAttribute trigger)
    {
        // Timer-triggered - no inbound header, so always generate a fresh valid traceparent (EC-056-1).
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

    /// <summary>HTTP trigger for E2E manual invocation (outside the 15-minute timer).</summary>
    /// <param name="context">Function invocation context; supplies the cancellation token.</param>
    /// <param name="req">The HTTP request; it must carry the <c>x-job-sign</c> header.</param>
    /// <returns>200 with the number of invites closed, or a 401 problem when the signature is missing or wrong.</returns>
    [Function("OrgInviteExpireHttp")]
    public async Task<HttpResponseData> RunHttp(
        FunctionContext context,
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "jobs/org-invite-expire")] HttpRequestData req)
    {
        if (!JobAuth.Verify(_config, req))
            return JobAuth.CreateProblem(req, 401, "Unauthenticated", "Invalid or missing signature.");

        var count = await _handler.RunAsync(_timeProvider.GetUtcNow().UtcDateTime, context.CancellationToken);
        return JobAuth.CreateSuccess(req, new { closed = count });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "f-org-invite-expire completed: {Count} invites closed")]
    private static partial void LogCompleted(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-org-invite-expire failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
