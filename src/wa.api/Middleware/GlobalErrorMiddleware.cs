using wa.domain.Errors;

namespace wa.api.Middleware;

/// <summary>
/// Directly inside the request log (so that line reports the mapped status) and, like it, inside CorrelationMiddleware (its log context is active). Maps every failure to TA-4.1.3 Problem+JSON:
/// <see cref="BusinessException"/> → its closed-list status + code (EC-056-2, never swallowed into 500), any other exception →
/// 500 INTERNAL with the full stack in Serilog but none in the body (TA-10.5); logs carry the route template (never the raw path) and business codes (never their message) per TA-9.4.
/// A request the API cannot read (bare 400/413/415 from binding and routing, or a <see cref="BadHttpRequestException"/>) → 400 VALIDATION. Minimal APIs answer unknown routes with an empty-body 404 —
/// rewritten here to a proper NOT_FOUND Problem so every 404/500 has the exact field set + correlationId.
/// </summary>
/// <param name="next">Next middleware in the pipeline.</param>
/// <param name="logger">Logger for failures; logs route templates and business codes, never raw paths or messages.</param>
public sealed partial class GlobalErrorMiddleware(RequestDelegate next, ILogger<GlobalErrorMiddleware> logger)
{
    /// <summary>TA-4.1.3 <c>details</c> text for a request the API cannot read; constant, so it never repeats the body, the parser message or a parameter name.</summary>
    internal const string UnreadableRequestDetails = "The request body or a request parameter is missing or malformed.";

    private readonly RequestDelegate _next = next;
    private readonly ILogger<GlobalErrorMiddleware> _logger = logger;

    /// <summary>Runs the rest of the pipeline and converts any exception, and any unknown-route 404 without a body, into a TA-4.1.3 Problem+JSON response.</summary>
    /// <param name="context">The current HTTP context.</param>
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (BusinessException business) // EC-056-2: own code keeps its TA-4.1.3 status — the table in ProblemCodes is the single source of truth
        {
            if (!context.Response.HasStarted)
                await ProblemWriter.WriteAsync(context, business.Status, business.Code, business.Message, business.Errors);
            // TA-9.4: the message can carry a file name — it stays in the Problem body only; the log gets code + status (correlationId links them).
            // TA-10.5: a 5xx business code (billing down) is an Error and keeps its cause; nothing else logs it.
            if (business.Status >= StatusCodes.Status500InternalServerError && business.InnerException is { } cause)
                LogBusinessServerError(_logger, cause, business.Code, business.Status);
            else
                LogBusinessError(_logger, business.Code, business.Status);
            return;
        }
        // 408 (body arrives too slowly) is a transient network failure, not an unreadable body: it stays 500 so the web client can retry and keep its draft.
        catch (BadHttpRequestException unreadable) when (unreadable.StatusCode != StatusCodes.Status408RequestTimeout) // the server failed to read the request (for example a body over Kestrel's size limit) while an endpoint or handler read it
        {
            await WriteUnreadableRequestAsync(context, unreadable.StatusCode);
            return;
        }
        catch (Exception unhandled) // non-business: 500 INTERNAL — stack stays in Serilog (TA-10.5), body gets the generic detail
        {
            LogUnhandledException(_logger, unhandled, LogRoute.Of(context)); // TA-9.4: route template, never the raw path
            if (!context.Response.HasStarted)
                await ProblemWriter.WriteAsync(context, ProblemCodes.StatusOf(ProblemCodes.Internal), ProblemCodes.Internal, "An internal server error occurred.");
            return;
        }

        if (context.Response.HasStarted)
            return;

        // Unknown route: minimal APIs set 404 with no body — rewrite to the exact TA-4.1.3 shape (correlationId included). Real 404s with a written body pass through untouched.
        if (context.Response.StatusCode == StatusCodes.Status404NotFound && BodyIsEmpty(context))
            await ProblemWriter.WriteAsync(context, ProblemCodes.StatusOf(ProblemCodes.NotFound), ProblemCodes.NotFound, "No route matches this request.");
        // Request that could not be bound: routing (415) and minimal-API binding (400, 413) set a bare status before any handler runs.
        else if (context.Response.StatusCode is StatusCodes.Status400BadRequest or StatusCodes.Status413PayloadTooLarge or StatusCodes.Status415UnsupportedMediaType && BodyIsEmpty(context))
            await WriteUnreadableRequestAsync(context, context.Response.StatusCode);
    }

    /// <summary>Answers 400 VALIDATION for every unreadable request: the closed code table owns the status, the original one goes to the log only.</summary>
    private async Task WriteUnreadableRequestAsync(HttpContext context, int originalStatus)
    {
        LogUnreadableRequest(_logger, LogRoute.Of(context), originalStatus); // TA-9.4: never the exception, its message can quote body text
        if (!context.Response.HasStarted)
            await ProblemWriter.WriteAsync(context, ProblemCodes.StatusOf(ProblemCodes.Validation), ProblemCodes.Validation, UnreadableRequestDetails);
    }

    // Kestrel's HttpResponseStream doesn't support Position — the empty-body check only works under TestServer, so treat it as best-effort evidence.
    private static bool BodyIsEmpty(HttpContext context)
    {
        try { return context.Response.Body.Position == 0; } catch (NotSupportedException) { return true; }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Business error {Code} (HTTP {Status})")]
    private static partial void LogBusinessError(ILogger logger, string code, int status);

    [LoggerMessage(Level = LogLevel.Error, Message = "Business error {Code} (HTTP {Status}) caused by a failed dependency")]
    private static partial void LogBusinessServerError(ILogger logger, Exception exception, string code, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unreadable request on {Route} (HTTP {Status}) — mapped to 400 VALIDATION")]
    private static partial void LogUnreadableRequest(ILogger logger, string route, int status);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception on {Route} — mapped to 500 INTERNAL")]
    private static partial void LogUnhandledException(ILogger logger, Exception exception, string route);
}
