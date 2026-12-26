using System.Text;
using wa.application.Ports;
using wa.domain.Errors;

namespace wa.api.Middleware;

/// <summary>
/// T-002-02 (TA-4.1.5, EC-002-1): generic HTTP idempotency middleware — protects POST endpoints
/// that accept an Idempotency-Key header. No transfer-specific logic: reads the header, checks
/// <see cref="IIdempotencyStore"/>, and on miss buffers the downstream response for replay.
///
/// Key lock (TA-4.1.5, #863): before the pipeline runs, the request claims the key by inserting a pending row (the primary key is the lock).
/// A same-key request that finds a fresh pending row waits up to 5 s, then answers 500 INTERNAL (the client treats a 5xx as unknown and retries);
/// a pending row older than 10 min is taken over. A 2xx is stored (never cancelled by a vanished client) and written out; anything else releases
/// the claim — a completed row is never deleted, so a handler that committed its result keeps its replay.
///
/// Path matching (simple prefix/suffix — no router):
///   POST /api/v1/transfers/draft/{draftId}/finalize
///   POST /api/v1/transfers/{id}/send
///   POST /api/v1/public/collections/{linkId}/submissions/draft/{draftId}/finalize
///   POST /api/v1/albums/{id}/contributions/draft/{draftId}/finalize
///   POST /api/v1/documents (exact path)
///   POST /api/v1/orgs (exact path)
///
/// Pipeline position: after IpRateLimiting, before SessionMiddleware, the request log and GlobalErrorMiddleware — on replay the
/// cached response is written directly (bypassing all three); on miss the full pipeline runs and
/// the resulting status + body are captured for future replays.
/// </summary>
/// <param name="next">Next middleware in the pipeline.</param>
/// <param name="store">Store that holds replayable responses by idempotency key.</param>
/// <param name="logger">Logger for the replay, still-running and store-failed messages (it logs the idempotency key and status code, never the body).</param>
/// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
public sealed partial class IdempotencyMiddleware(
    RequestDelegate next,
    IIdempotencyStore store,
    ILogger<IdempotencyMiddleware> logger,
    TimeProvider timeProvider)
{
    private readonly RequestDelegate _next = next;
    private readonly IIdempotencyStore _store = store;
    private readonly ILogger<IdempotencyMiddleware> _logger = logger;
    private readonly TimeProvider _timeProvider = timeProvider;

    // Protocol internals of the key lock, not product limits (TA-3.4 does not apply; they never vary by plan or flag).
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>A pending claim older than this is assumed dead and may be taken over; it must exceed the longest finalize (server-side blob copy).</summary>
    private static readonly TimeSpan TakeoverAfter = TimeSpan.FromMinutes(10);

    /// <summary>For finalize and send POSTs that carry an <c>Idempotency-Key</c>, replays the stored response of an earlier identical request, or claims the key, runs the pipeline and stores the response of this one when it succeeds.</summary>
    /// <param name="context">The current HTTP context.</param>
    public async Task InvokeAsync(HttpContext context)
    {
        // Only POST requests on idempotency-protected paths.
        if (string.Equals(context.Request.Method, "POST", StringComparison.OrdinalIgnoreCase) is false)
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path.Value ?? string.Empty;
        if (!IsProtectedPath(path))
        {
            await _next(context);
            return;
        }

        // No Idempotency-Key header → pass through (no protection for that request).
        var key = context.Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (string.IsNullOrEmpty(key))
        {
            await _next(context);
            return;
        }

        var deadline = _timeProvider.GetUtcNow() + WaitLimit;
        while (true)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var entry = await _store.FindAsync(key, context.RequestAborted);

            // Completed and not expired: replay the stored response.
            if (entry is { ResultJson: { } json } && entry.ExpiresAtUtc > now)
            {
                LogIdempotentReplay(_logger, key, entry.StatusCode);
                context.Response.StatusCode = entry.StatusCode;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(json, Encoding.UTF8);
                return;
            }

            // No row, an expired row, or a stale pending row: try to claim the key.
            var claimable = entry is null || entry.ExpiresAtUtc <= now || entry.CreatedAtUtc <= now - TakeoverAfter;
            if (claimable)
            {
                if (await _store.TryClaimAsync(key, entry, context.RequestAborted))
                {
                    await RunClaimedAsync(context, key);
                    return;
                }

                continue; // another request claimed it first: re-read at once
            }

            // A fresh pending row: the first request is still running.
            if (_timeProvider.GetUtcNow() >= deadline)
            {
                LogStillRunning(_logger, key);
                await ProblemWriter.WriteAsync(context, ProblemCodes.StatusOf(ProblemCodes.Internal), ProblemCodes.Internal, "A request with this Idempotency-Key is still running. Try again later.");
                return;
            }

            await Task.Delay(PollInterval, _timeProvider, context.RequestAborted);
        }
    }

    /// <summary>Runs the pipeline for a request that holds the claim, stores a 2xx outcome and releases the claim otherwise.</summary>
    private async Task RunClaimedAsync(HttpContext context, string key)
    {
        // Buffer the downstream response so we can store it for future replays.
        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        var stored = false;
        try
        {
            context.Response.Body = buffer;
            await _next(context);
            context.Response.Body = originalBody;

            // Only cache successful responses (2xx) — errors are not idempotent-safe to replay.
            if (context.Response.StatusCode is >= 200 and < 300)
            {
                var body = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
                try
                {
                    // CancellationToken.None: a vanished client must not stop the store, the retry replays it (#863).
                    await _store.SaveAsync(key, body, context.Response.StatusCode, CancellationToken.None);
                    stored = true;
                }
                catch (Exception ex)
                {
                    LogSaveFailed(_logger, ex, key);
                }
            }

            // Write the buffered response to the client (non-2xx writes through uncached).
            await originalBody.WriteAsync(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), context.RequestAborted);
        }
        finally
        {
            context.Response.Body = originalBody;
            if (!stored)
                await _store.ReleaseAsync(key, CancellationToken.None); // only deletes a pending row; a completed one stays
        }
    }

    /// <summary>Matches the six idempotency-protected POST paths (TA-4.1.5).</summary>
    private static bool IsProtectedPath(string path)
    {
        // POST /api/v1/transfers/draft/{draftId}/finalize
        if (path.StartsWith("/api/v1/transfers/draft/", StringComparison.Ordinal) && path.EndsWith("/finalize", StringComparison.Ordinal))
            return true;

        // POST /api/v1/transfers/{id}/send
        if (path.StartsWith("/api/v1/transfers/", StringComparison.Ordinal) && path.EndsWith("/send", StringComparison.Ordinal))
            return true;

        // POST /api/v1/public/collections/{linkId}/submissions/draft/{draftId}/finalize (US-026-01)
        if (path.StartsWith("/api/v1/public/collections/", StringComparison.Ordinal)
            && path.Contains("/submissions/draft/", StringComparison.Ordinal)
            && path.EndsWith("/finalize", StringComparison.Ordinal))
            return true;

        // POST /api/v1/albums/{id}/contributions/draft/{draftId}/finalize (US-036-01)
        if (path.StartsWith("/api/v1/albums/", StringComparison.Ordinal)
            && path.Contains("/contributions/draft/", StringComparison.Ordinal)
            && path.EndsWith("/finalize", StringComparison.Ordinal))
            return true;

        // POST /api/v1/documents (US-030-01) — an exact path: the draft route under it is not protected.
        if (string.Equals(path, "/api/v1/documents", StringComparison.Ordinal))
            return true;

        // POST /api/v1/orgs (US-040-01, TA-4.2 #50) — an exact path.
        if (string.Equals(path, "/api/v1/orgs", StringComparison.Ordinal))
            return true;

        return false;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Idempotency hit for key {Key} — replaying {Status}")]
    private static partial void LogIdempotentReplay(ILogger logger, string key, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Idempotency key {Key} still running after the wait; answering 500")]
    private static partial void LogStillRunning(ILogger logger, string key);

    [LoggerMessage(Level = LogLevel.Error, Message = "Idempotency result for key {Key} could not be stored")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception, string key);
}
