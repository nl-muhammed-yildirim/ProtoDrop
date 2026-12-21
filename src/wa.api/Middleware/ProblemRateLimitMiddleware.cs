using AspNetCoreRateLimit;
using Microsoft.Extensions.Options;

namespace wa.api.Middleware;

/// <summary>
/// <see cref="IpRateLimitMiddleware"/> whose breach response is the one the RequestBlockedBehaviorAsync hook already wrote (Problem+JSON + Retry-After, TA-4.1.3).
/// The library sets the status and Retry-After again after that hook; on a response the hook committed this throws, so the second write is skipped.
/// </summary>
/// <param name="next">Next middleware in the pipeline.</param>
/// <param name="processingStrategy">The library's counter strategy.</param>
/// <param name="options">The rate-limit options (rules and the breach hook).</param>
/// <param name="policyStore">The library's IP policy store.</param>
/// <param name="config">The library's rate-limit configuration.</param>
/// <param name="logger">Library logger.</param>
public sealed class ProblemRateLimitMiddleware(
    RequestDelegate next, IProcessingStrategy processingStrategy, IOptions<IpRateLimitOptions> options, IIpPolicyStore policyStore,
    IRateLimitConfiguration config, ILogger<IpRateLimitMiddleware> logger)
    : IpRateLimitMiddleware(next, processingStrategy, options, policyStore, config, logger)
{
    /// <inheritdoc />
    public override Task ReturnQuotaExceededResponse(HttpContext httpContext, RateLimitRule rule, string retryAfter) =>
        httpContext.Response.HasStarted ? Task.CompletedTask : base.ReturnQuotaExceededResponse(httpContext, rule, retryAfter);
}
