using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.UseCases.Billing;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Transfers;
using wa.domain.Correlation;

namespace wa.workers;

/// <summary>
/// T-005-01: f-expire Azure Function — timer every 15 min, concurrency 1 (TA-6.2).
/// Claims its window via JobRun (TA-6.1) so scale-out instances don't double-process (FR-005-9).
/// T-005-04: HTTP trigger for E2E manual invocation.
/// US-022-04: also runs the schedule sub-step (Scheduled → Active + transfer.created re-emit) after expiry.
/// US-028-01: also runs the collection-due sub-step (Open → PastDue + collection.status_changed) after the billing steps;
/// US-028-03: the same step closes PastDue collections at the grace end (PastDue → Closed).
/// #863 (TA-6.3 step 0): first re-sends transfer.created (and other) outbox rows that never reached the broker.
/// </summary>
/// <param name="handler">Handler that marks overdue transfers expired.</param>
/// <param name="scheduled">Handler that activates scheduled transfers that are due.</param>
/// <param name="billingEmails">Handler that queues the payment-failed reminder emails.</param>
/// <param name="billingGrace">Handler that downgrades users whose billing grace ended.</param>
/// <param name="collectionDue">Handler that flips due Open collections to PastDue and PastDue collections past their grace to Closed.</param>
/// <param name="scimSyncAge">Handler that reports the age of the last SCIM sync per organization (US-039-03).</param>
/// <param name="outbox">Relay that re-sends unpublished outbox rows (TA-4.1.7 at least once).</param>
/// <param name="logger">Logger for the job run (carries the generated correlation ids).</param>
/// <param name="config">Configuration source for the <c>Wa:Jobs:SignKey</c> that guards the HTTP trigger.</param>
/// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
public partial class ExpireFunction(
    ExpireTransfersHandler handler,
    ActivateScheduledTransfersHandler scheduled,
    SendBillingEmailsHandler billingEmails,
    EndBillingGraceHandler billingGrace,
    MarkCollectionsPastDueHandler collectionDue,
    ReportScimSyncAgeHandler scimSyncAge,
    IOutboxRelay outbox,
    ILogger<ExpireFunction> logger,
    IConfiguration config,
    TimeProvider timeProvider)
{
    private readonly ExpireTransfersHandler _handler = handler;
    private readonly ActivateScheduledTransfersHandler _scheduled = scheduled;
    private readonly SendBillingEmailsHandler _billingEmails = billingEmails;
    private readonly EndBillingGraceHandler _billingGrace = billingGrace;
    private readonly MarkCollectionsPastDueHandler _collectionDue = collectionDue;
    private readonly ReportScimSyncAgeHandler _scimSyncAge = scimSyncAge;
    private readonly IOutboxRelay _outbox = outbox;
    private readonly ILogger<ExpireFunction> _logger = logger;
    private readonly IConfiguration _config = config;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <summary>Timer entry point (every 15 minutes): first re-sends unpublished outbox rows (#863), then expires overdue transfers and runs the scheduled-send, billing-email, billing-grace and collection-due sub-steps in that order inside one try block; an exception in any step is logged and rethrown, so the remaining steps are skipped until the next run.</summary>
    /// <param name="context">Function invocation context.</param>
    /// <param name="trigger">Timer trigger metadata (schedule status); not used.</param>
    [Function("Expire")]
    public async Task Run(
        FunctionContext context,
        [TimerTrigger("0 */15 * * * *")] TimerTriggerAttribute trigger)
    {
        // T-012-01: timer-triggered — no inbound header, so always generate a fresh valid traceparent (EC-056-1).
        var tp = W3CTraceParser.New();
        using var scope = _logger.BeginScope(new Dictionary<string, object?> { ["CorrelationId"] = tp.CorrelationId, ["TraceParent"] = tp.ToHeader() });

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            // #863 (TA-6.3 step 0): re-send outbox rows that never reached the broker. First, so a failing later step never starves it.
            var relayed = await _outbox.RelayAsync(now, context.CancellationToken);
            LogOutboxRelayed(_logger, relayed);

            var count = await _handler.RunAsync(now, context.CancellationToken);
            LogExpired(_logger, count);

            // US-022-04 (D-2): flip due Scheduled transfers to Active and re-emit transfer.created. After expiry so an
            // expired Scheduled row is swept first (AC-022-5); own JobRun claim.
            var activated = await _scheduled.RunAsync(now, context.CancellationToken);
            LogScheduleActivated(_logger, activated);

            // US-019-04 (D-6): billing email sub-step; each send is gated by its own JobRun step claim.
            var billingCount = await _billingEmails.RunAsync(now, context.CancellationToken);
            LogBillingEmailsQueued(_logger, billingCount);

            // US-019-05 (D-4): end expired billing grace periods (downgrade to Free), after the email step.
            var graceCount = await _billingGrace.RunAsync(now, context.CancellationToken);
            LogBillingGraceDowngraded(_logger, graceCount);

            // US-028-01 (FR-028-6) + US-028-03 (FR-028-3): flip due Open collections to PastDue, then close PastDue ones past their grace,
            // emitting collection.status_changed for each (own JobRun claim).
            var due = await _collectionDue.RunAsync(now, context.CancellationToken);
            LogCollectionsDue(_logger, due.PastDue, due.Closed);

            // US-039-03: report the age of the last SCIM sync (metric scim.last_sync_age_seconds), after the collection step.
            var scimReported = await _scimSyncAge.RunAsync(context.CancellationToken);
            LogScimSyncAge(_logger, scimReported);
        }
        catch (Exception ex)
        {
            LogFailed(_logger, ex);
            throw; // Azure Functions retries on unhandled exception; JobRun claim prevents double-processing.
        }
    }

    /// <summary>T-005-04: HTTP trigger for E2E manual invocation (accelerates the 15-min timer).</summary>
    /// <param name="context">Function invocation context; supplies the cancellation token.</param>
    /// <param name="req">The HTTP request; it must carry the <c>x-job-sign</c> header.</param>
    /// <returns>200 with the counts of the steps that ran, or a 401 problem when the signature is missing or wrong.</returns>
    [Function("ExpireHttp")]
    public async Task<HttpResponseData> RunHttp(
        FunctionContext context,
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "jobs/expire")] HttpRequestData req)
    {
        if (!JobAuth.Verify(_config, req))
            return JobAuth.CreateProblem(req, 401, "Unauthenticated", "Invalid or missing signature.");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var count = await _handler.RunAsync(now, context.CancellationToken);
        // US-022-04: same order as the timer — expiry first, then the schedule step (its own "schedule" JobRun claim).
        var activated = await _scheduled.RunAsync(now, context.CancellationToken);
        // US-028-01: then the collection-due step (its own "collection-due" claim), so E2E can accelerate it too.
        var due = await _collectionDue.RunAsync(now, context.CancellationToken);
        return JobAuth.CreateSuccess(req, new { expired = count, activated, pastDue = due.PastDue, closed = due.Closed });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire outbox: {Count} events re-published")]
    private static partial void LogOutboxRelayed(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire completed: {Count} transfers expired")]
    private static partial void LogExpired(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire schedule: {Count} transfers activated")]
    private static partial void LogScheduleActivated(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire billing emails: {Count} queued")]
    private static partial void LogBillingEmailsQueued(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire billing grace: {Count} downgraded")]
    private static partial void LogBillingGraceDowngraded(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire collection due: {PastDue} past due, {Closed} closed")]
    private static partial void LogCollectionsDue(ILogger logger, int pastDue, int closed);

    [LoggerMessage(Level = LogLevel.Information, Message = "f-expire scim sync age: {Count} organizations reported")]
    private static partial void LogScimSyncAge(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "f-expire failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
