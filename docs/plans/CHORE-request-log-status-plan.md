# CHORE-request-log-status plan — the request log reports the status the client receives

Issue #909. Architecture: TA-4.1.3 (error format), TA-4.1.5 (idempotency), TA-9.4 (PII in logs), TA-10.5 (logging).

## 1. Goal

The per-request log line carries the status the client really receives, and no mapped exception. **Exit check:** `RequestLogStatusTests` has 10 failures on 11a671d and 0 after the change; AGENT.md section 4 gate green.

## 2. Design & Decisions

- **D1 Move one registration** (TA-10.5). UseSerilogRequestLogging goes from the innermost position to directly outside GlobalErrorMiddleware, after SessionMiddleware. CorrelationMiddleware stays outside it, so CorrelationId and TraceParent stay in the log context. New order: SecurityHeaders, Cors, Correlation, IpRateLimiting, Idempotency, Session, **request log**, GlobalError, PlanContext, endpoints.
- **D2 No custom level.** Serilog's default gives Error for an exception or a status above 499, otherwise Information. With the mapped status that is the TA-10.5 rule.
- **D3 Route template.** WebApplication runs routing before all user middleware, so `LogRoute.Of` sees the endpoint at the new position. A routing 415 and an unknown path have no route endpoint and log `(unmatched)`, as today.
- **D4 Not further out.** Outside Idempotency, every replay would get a request line. That is new behaviour and not wanted. The limiter is further out still, so a 429 also stays without a line.
- **D5 A 5xx business error keeps its cause.** This is the one addition to the move. BILLING_UNAVAILABLE (503) wraps the real cause as inner exception. For "Stripe secret key is not configured", "Plan price not wired to Stripe" and "not valid JSON" the request log chain is today the **only** place that names it, so the move alone would lose it. GlobalErrorMiddleware therefore logs a business error with status 500 or higher **and** an inner exception as Error with that inner exception. It replaces the Warning line for that case; every other business error keeps the existing Warning. These inner messages are our own constants, a status number or a transport/parser text, and are all in the log today.
- **D6 Edge cases** (checked at the new position):
  - Exception after the response started: GlobalError swallows it, the line says the sent status (200, Information) and the Error line keeps the stack. Tested.
  - Client abort: GlobalError maps the cancellation to 500 as today, so the line stays Error 500; the stack is logged once instead of twice. Level unchanged on purpose.
  - PlanContextMiddleware throws: today there is no request line at all; now there is one with 500.
  - GlobalErrorMiddleware itself throws: the line is Error 500 with that exception, which is correct, because nothing mapped it.
- **D7 Tests** run the real Program.cs through WebApplicationFactory. Program.cs has no hook for extra sinks, so the factory registers Serilog again with the same levels and enrichment plus a sink; the last registration wins and becomes Serilog's static logger, which the request log uses. The project runs its tests serially (`tests/wa.api.integration/xunit.runner.json`), and events are filtered on the correlationId the test sends, so another live host cannot disturb them.

No new package, ProblemCode, schema, limit or env var. ThrowOnBadRequest stays false (CHORE-bad-request-body D1).

## 3. Implementation Plan

The code below was compiled and run in this tree, then removed. Copy it verbatim.

1. **Test first.** Create the test file from 3.1. Run:

   ```
   dotnet test tests/wa.api.integration -p:VSTestTestCaseFilter="FullyQualifiedName~RequestLogStatusTests"
   ```

   Expected on untouched source: **10 failed, 3 passed, 13 total**. The failures are wrong status in the request line (500 instead of 400, 401, 403, 404, 503 or 200; 415 instead of 400), or, for the real 500, an exception on the request line. (VSTestTestCaseFilter is the MSBuild name of the usual filter option; use either.) The 3 that pass are guards: bare 400 from binding, bare 404, idempotency replay.

   | AC | Test |
   |---|---|
   | AC-1 | `BusinessError_LogsItsOwnStatus_BelowError_WithoutExceptionOrMessage` (4 cases) |
   | AC-2 | `UnhandledException_LogsError500_WithItsStackOnce`, `BusinessServerError_LogsError503_WithItsCauseOnce`, `ExceptionAfterTheResponseStarted_LogsTheSentStatus_AndTheStackOnce` |
   | AC-3 | `AssertRequestLine`, called by every case that expects a line: one line, correlationId, route template |
   | AC-4 | `RewrittenStatus_IsLoggedAsTheClientReceivesIt` (4 cases), `BodyOverTheServerLimit_IsLoggedAs400` |
   | AC-5 | `IdempotentReplay_IsServedFromTheStore_WithoutARequestLine` (fails if the registration is put outside Idempotency; verified), plus the existing session, send and finalize tests |

2. Apply the source diff under FILES FOR CODER.
3. Run step 1 again, then the neighbours. Expected: 13 of 13, and 106 of 106.

   ```
   dotnet test tests/wa.api.integration -p:VSTestTestCaseFilter="FullyQualifiedName~RequestLogStatusTests|FullyQualifiedName~UnreadableBodyTests|FullyQualifiedName~GlobalErrorMiddlewareTests|FullyQualifiedName~PipelineTests|FullyQualifiedName~NeutralLogSlotTests|FullyQualifiedName~SessionMiddlewareFailClosedTests"
   ```

4. The dotnet format check of AGENT.md section 4, `node scripts/check-telemetry-pii.mjs` and `node scripts/check-telemetry-pii.mjs selftest`: all exit 0.
5. The .NET part of the AGENT.md section 4 gate (domain, application, workers, full integration; Docker must run; use a background run, it takes well over 15 minutes). No web change, so no web gate.
6. Commit only the files in the table: `fix: CHORE-request-log-status — the request log reports the status the client receives`.

### 3.1 RequestLogStatusTests

```csharp
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using wa.api.Middleware;
using wa.application.Limits;
using wa.application.Ports;
using wa.domain.Errors;

namespace wa.api.integration;

/// <summary>
/// CHORE-request-log-status (#909, TA-10.5 / TA-9.4): the request log line reports the status the client receives.
/// Runs the real Program.cs pipeline, because the registration order is what is tested. No containers: a fake sender ends every case.
/// </summary>
public class RequestLogStatusTests
{
    private const string Secret = "secret-q3-report.pdf"; // file name inside an exception message; must never reach the log
    private const string LinkId = "abcd2345";
    private const string Id = "0f8fad5bd9cb469fa16570867728950e";
    private const string TraceId = "a1b2c3d4e5f60718293a4b5c6d7e8f90"; // correlationId = first 8 characters
    private const string UnlockPath = $"/api/v1/public/transfers/{LinkId}/unlock";
    private const string UnlockRoute = "/api/v1/public/transfers/{linkId}/unlock";
    private const string SubmissionFinalizePath = $"/api/v1/public/collections/{LinkId}/submissions/draft/{Id}/finalize";
    private const string ValidFiles = $$"""{"files":[{"fileId":"{{Id}}","name":"a.txt","sizeBytes":1}]}""";
    private const string StartedPath = "/request-log-test/started";

    // Same values as HealthFailureTests: Program.cs reads them while the host is built. No container listens there and none is needed.
    static RequestLogStatusTests()
    {
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", "http://127.0.0.1:10000/devstoreaccount1");
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==");
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", "test-jwt-secret");
    }

    [Theory]
    [InlineData(ProblemCodes.Validation, 400)]
    [InlineData(ProblemCodes.WrongPassword, 401)]
    [InlineData(ProblemCodes.Forbidden, 403)]
    [InlineData(ProblemCodes.NotFound, 404)]
    public async Task BusinessError_LogsItsOwnStatus_BelowError_WithoutExceptionOrMessage(string code, int status) // AC-1, AC-3
    {
        // The endpoints pass the handler exception as inner exception, so the file name is in the chain twice.
        using var factory = new TestFactory(() => new BusinessException(code, $"File '{Secret}' is wrong.", new InvalidOperationException(Secret)));

        using var response = await PostAsync(factory, UnlockPath, """{"password":"x"}""");

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Contains(Secret, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal); // the client still gets the message
        AssertRequestLine(factory, status, LogEventLevel.Information, UnlockRoute);
        AssertNoExceptionAndNoSecret(factory);
    }

    [Fact]
    public async Task UnhandledException_LogsError500_WithItsStackOnce() // AC-2
    {
        using var factory = new TestFactory(() => new InvalidOperationException("boom"));

        using var response = await PostAsync(factory, UnlockPath, """{"password":"x"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        AssertRequestLine(factory, 500, LogEventLevel.Error, UnlockRoute);
        var withStack = Assert.Single(factory.Events, e => e.Exception is not null);
        Assert.Equal(LogEventLevel.Error, withStack.Level);
        Assert.IsType<InvalidOperationException>(withStack.Exception);
    }

    [Fact]
    public async Task BusinessServerError_LogsError503_WithItsCauseOnce() // AC-2 / TA-10.5: the only log line that names why billing is down
    {
        using var factory = new TestFactory(() => new BusinessException(ProblemCodes.BillingUnavailable, "Billing is down.", new InvalidOperationException("key missing")));

        using var response = await PostAsync(factory, UnlockPath, """{"password":"x"}""");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertRequestLine(factory, 503, LogEventLevel.Error, UnlockRoute);
        var withCause = Assert.Single(factory.Events, e => e.Exception is not null);
        Assert.Equal(LogEventLevel.Error, withCause.Level);
        Assert.Equal("key missing", withCause.Exception!.Message);
    }

    [Fact]
    public async Task ExceptionAfterTheResponseStarted_LogsTheSentStatus_AndTheStackOnce() // AC-2: the client already has the 200
    {
        using var factory = new TestFactory(() => new InvalidOperationException("not used"));

        using var response = await PostAsync(factory, StartedPath, null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertRequestLine(factory, 200, LogEventLevel.Information, LogRoute.Unmatched);
        Assert.Equal(LogEventLevel.Error, Assert.Single(factory.Events, e => e.Exception is not null).Level);
    }

    [Theory]
    [InlineData(UnlockPath, "{", "application/json", 400, UnlockRoute)] // hand-parsed body
    [InlineData("/api/v1/transfers/draft", "{", "application/json", 400, "/api/v1/transfers/draft")] // bare 400 from binding
    [InlineData("/api/v1/transfers/draft", "x", "text/plain", 400, LogRoute.Unmatched)] // bare 415 from routing
    [InlineData("/no-such-route", "x", "text/plain", 404, LogRoute.Unmatched)] // bare 404
    public async Task RewrittenStatus_IsLoggedAsTheClientReceivesIt(string path, string body, string contentType, int status, string route) // AC-4
    {
        using var factory = new TestFactory(() => new InvalidOperationException("not used"));

        using var response = await PostAsync(factory, path, body, contentType);

        Assert.Equal(status, (int)response.StatusCode);
        AssertRequestLine(factory, status, LogEventLevel.Information, route);
        AssertNoExceptionAndNoSecret(factory);
    }

    [Fact]
    public async Task BodyOverTheServerLimit_IsLoggedAs400() // AC-4: Kestrel's 413 exception, rewritten to 400 VALIDATION
    {
        using var factory = new TestFactory(() => new BadHttpRequestException(Secret, StatusCodes.Status413PayloadTooLarge));

        using var response = await PostAsync(factory, UnlockPath, """{"password":"x"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertRequestLine(factory, 400, LogEventLevel.Information, UnlockRoute);
        AssertNoExceptionAndNoSecret(factory);
    }

    [Fact]
    public async Task IdempotentReplay_IsServedFromTheStore_WithoutARequestLine() // AC-5
    {
        using var factory = new TestFactory(() => new InvalidOperationException("the handler must not run"));
        factory.Idempotency.Entry = new IdempotencyEntry("key-1", """{"replayed":true}""", 200, DateTime.UtcNow.AddHours(1));

        using var response = await PostAsync(factory, SubmissionFinalizePath, ValidFiles, idempotencyKey: "key-1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"replayed":true}""", await response.Content.ReadAsStringAsync());
        Assert.Empty(RequestLines(factory));
    }

    private static async Task<HttpResponseMessage> PostAsync(TestFactory factory, string path, string? body, string contentType = "application/json", string? idempotencyKey = null)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = body is null ? null : new StringContent(body, Encoding.UTF8, contentType) };
        request.Headers.Add("traceparent", $"00-{TraceId}-00f067aa0ba902b7-01");
        if (idempotencyKey is not null)
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        return await client.SendAsync(request);
    }

    private static List<LogEvent> RequestLines(TestFactory factory) =>
        factory.Events.Where(e => e.MessageTemplate.Text.StartsWith("HTTP {RequestMethod} {RequestPath} responded", StringComparison.Ordinal)).ToList();

    private static void AssertRequestLine(TestFactory factory, int status, LogEventLevel level, string route)
    {
        var line = Assert.Single(RequestLines(factory));
        Assert.Equal(status, Assert.IsType<ScalarValue>(line.Properties["StatusCode"]).Value);
        Assert.Equal(level, line.Level);
        Assert.Null(line.Exception);
        Assert.Equal(TraceId[..8], Assert.IsType<ScalarValue>(line.Properties["CorrelationId"]).Value); // AC-3
        Assert.Equal(route, Assert.IsType<ScalarValue>(line.Properties["RequestPath"]).Value); // AC-3: route template, never the raw path
    }

    private static void AssertNoExceptionAndNoSecret(TestFactory factory) =>
        Assert.All(factory.Events, e =>
        {
            Assert.Null(e.Exception);
            Assert.DoesNotContain(Secret, e.RenderMessage(), StringComparison.Ordinal);
            Assert.DoesNotContain(e.Properties.Values, p => p.ToString().Contains(Secret, StringComparison.Ordinal));
        });

    /// <summary>Real Program.cs host; only the log output, the MediatR sender, the idempotency store and the feature gates are replaced.</summary>
    private sealed class TestFactory(Func<Exception> failure) : WebApplicationFactory<Program>
    {
        private readonly RecordingSink _sink = new();

        public StubIdempotencyStore Idempotency { get; } = new();

        /// <summary>Events of this test's requests only: the request log writes to Serilog's static logger, which other hosts share.</summary>
        public IReadOnlyList<LogEvent> Events => _sink.Events
            .Where(e => e.Properties.TryGetValue("CorrelationId", out var id) && id is ScalarValue { Value: string value } && value == TraceId[..8])
            .ToList();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.ConfigureServices(services =>
            {
                // Same levels and enrichment as Program.cs, but into the sink. The last registration wins and becomes the static logger when the host starts.
                services.AddSerilog((_, configuration) => configuration
                    .Enrich.FromLogContext()
                    .MinimumLevel.Information()
                    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                    .MinimumLevel.Override("AspNetCoreRateLimit", LogEventLevel.Warning)
                    .WriteTo.Sink(_sink));
                services.AddSingleton<IStartupFilter, StartedResponseFilter>();
                services.RemoveAll<ISender>();
                services.AddSingleton<ISender>(new FailingSender(failure));
                services.RemoveAll<IIdempotencyStore>();
                services.AddSingleton<IIdempotencyStore>(Idempotency);
                services.RemoveAll<IFlagResolver>(); // feature.collect on, without a database
                services.AddSingleton<IFlagResolver, GatesOn>();
            });
        }
    }

    private sealed class RecordingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }

    /// <summary>Adds a path behind all of Program's middleware that sends 200 and part of a body, then throws (same injection point as PipelineTests).</summary>
    private sealed class StartedResponseFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Map(StartedPath, branch => branch.Run(async context =>
            {
                await context.Response.WriteAsync("partial");
                await context.Response.Body.FlushAsync();
                throw new InvalidOperationException("after start");
            }));
        };
    }

    private sealed class FailingSender(Func<Exception> failure) : ISender
    {
        public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) => throw failure();

        public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default) where TRequest : IRequest => throw failure();

        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => throw failure();

        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw failure();

        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) => throw failure();
    }

    private sealed class StubIdempotencyStore : IIdempotencyStore
    {
        public IdempotencyEntry? Entry { get; set; }

        public Task<IdempotencyEntry?> FindAsync(string key, CancellationToken ct) => Task.FromResult(Entry);

        public Task SaveAsync(string key, string resultJson, int statusCode, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class GatesOn : IFlagResolver
    {
        public Task<T> ResolveFlag<T>(string key, T defaultValue, CancellationToken cancellationToken = default) => Task.FromResult((T)(object)true);
    }
}
```

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `tests/wa.api.integration/RequestLogStatusTests.cs` | CREATE | Section 3.1, verbatim |
| `src/wa.api/Program.cs` | MODIFY | Move UseSerilogRequestLogging directly before GlobalErrorMiddleware; correct three order comments |
| `src/wa.api/Middleware/GlobalErrorMiddleware.cs` | MODIFY | Position text in the summary; 5xx business error with a cause logs as Error (D5) |
| `src/wa.api/Middleware/CorrelationMiddleware.cs` | MODIFY | Comment only: it is not the first middleware |
| `src/wa.api/Middleware/IdempotencyMiddleware.cs` | MODIFY | Comment only: position relative to Session and the request log |
| `src/wa.api/Middleware/BusinessException.cs` | MODIFY | XML docs only: when the inner exception is logged |
| `src/wa.api/Endpoints/AuthEndpoints.cs` | MODIFY | Comment only: the chain of a 4xx is no longer logged |
| `src/wa.api/Endpoints/RequestJson.cs` | MODIFY | Comment only: reason for dropping the inner exception |

Checked and still correct, so not changed: the comments in SessionMiddleware, LogRoute and PlanContextMiddleware. No signature changes, so there are no callers to update. All files use LF.

```diff
--- a/src/wa.api/Endpoints/AuthEndpoints.cs
+++ b/src/wa.api/Endpoints/AuthEndpoints.cs
@@ -39,7 +39,7 @@ internal static class AuthEndpoints
             catch (SignupValidationException ex)
             {
                 // T-056 pipeline maps BusinessException → Problem+JSON; no new code — reuse VALIDATION (TA-4.1.3).
-                // Preserve the exception chain: the inner keeps its stack trace (Serilog), wire shape still comes from Code + the pipeline.
+                // The inner exception is for debugging only: a 4xx logs its code and status, never the chain (TA-9.4). The wire shape comes from Code + the pipeline.
                 throw new BusinessException(ProblemCodes.Validation, ex.Message, ex);
             }
             catch (LoginWrongPasswordException ex)
--- a/src/wa.api/Endpoints/RequestJson.cs
+++ b/src/wa.api/Endpoints/RequestJson.cs
@@ -27,7 +27,7 @@ internal static class RequestJson
         }
         catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or OverflowException)
         {
-            // TA-9.4: no inner exception on purpose. The parser message can quote body text and the request log writes the whole exception chain.
+            // TA-9.4: no inner exception on purpose. The parser message can quote body text, so it must not travel with an exception that a later log line could write.
             throw new BusinessException(ProblemCodes.Validation, GlobalErrorMiddleware.UnreadableRequestDetails);
         }
     }
--- a/src/wa.api/Middleware/BusinessException.cs
+++ b/src/wa.api/Middleware/BusinessException.cs
@@ -14,10 +14,10 @@ public sealed class BusinessException : Exception
     public BusinessException(string code, string details)
         : base(details) => Code = code;
 
-    /// <summary>Preserves the inner exception so its stack trace survives — the wire shape still comes from <see cref="Code"/> + the pipeline.</summary>
+    /// <summary>Keeps the cause. It is logged only when <see cref="Code"/> is a 5xx code (TA-10.5); for a 4xx code nothing of the chain reaches the log (TA-9.4). The wire shape still comes from <see cref="Code"/> + the pipeline.</summary>
     /// <param name="code">A closed TA-4.1.3 problem code from <see cref="ProblemCodes"/>.</param>
     /// <param name="details">Human-readable explanation returned to the client as the problem <c>details</c> field.</param>
-    /// <param name="innerException">The original exception; only its stack trace is kept, the response is built from <paramref name="code"/>.</param>
+    /// <param name="innerException">The original exception; never sent to the client, the response is built from <paramref name="code"/>.</param>
     public BusinessException(string code, string details, Exception innerException)
         : base(details, innerException) => Code = code;
 
--- a/src/wa.api/Middleware/CorrelationMiddleware.cs
+++ b/src/wa.api/Middleware/CorrelationMiddleware.cs
@@ -4,7 +4,7 @@ using Serilog.Context;
 namespace wa.api.Middleware;
 
 /// <summary>
-/// First middleware in the pipeline (FR-056-1): validates or generates the W3C traceparent, stores it in
+/// Runs before every middleware that logs (FR-056-1; only the security headers and CORS run earlier): validates or generates the W3C traceparent, stores it in
 /// <see cref="CorrelationContext"/>, and pushes correlationId + traceparent into Serilog's log context so every
 /// log line for this request/response pair carries them. Echoes the header back (TA-10.1 "traceparent in → out").
 /// </summary>
--- a/src/wa.api/Middleware/GlobalErrorMiddleware.cs
+++ b/src/wa.api/Middleware/GlobalErrorMiddleware.cs
@@ -3,7 +3,7 @@ using wa.domain.Errors;
 namespace wa.api.Middleware;
 
 /// <summary>
-/// Second in the pipeline (after CorrelationMiddleware so its log context is active). Maps every failure to TA-4.1.3 Problem+JSON:
+/// Directly inside the request log (so that line reports the mapped status) and, like it, inside CorrelationMiddleware (its log context is active). Maps every failure to TA-4.1.3 Problem+JSON:
 /// <see cref="BusinessException"/> → its closed-list status + code (EC-056-2, never swallowed into 500), any other exception →
 /// 500 INTERNAL with the full stack in Serilog but none in the body (TA-10.5); logs carry the route template (never the raw path) and business codes (never their message) per TA-9.4.
 /// A request the API cannot read (bare 400/413/415 from binding and routing, or a <see cref="BadHttpRequestException"/>) → 400 VALIDATION. Minimal APIs answer unknown routes with an empty-body 404 —
@@ -32,7 +32,11 @@ public sealed partial class GlobalErrorMiddleware(RequestDelegate next, ILogger<
             if (!context.Response.HasStarted)
                 await ProblemWriter.WriteAsync(context, business.Status, business.Code, business.Message, business.Errors);
             // TA-9.4: the message can carry a file name — it stays in the Problem body only; the log gets code + status (correlationId links them).
-            LogBusinessError(_logger, business.Code, business.Status);
+            // TA-10.5: a 5xx business code (billing down) is an Error and keeps its cause; nothing else logs it.
+            if (business.Status >= StatusCodes.Status500InternalServerError && business.InnerException is { } cause)
+                LogBusinessServerError(_logger, cause, business.Code, business.Status);
+            else
+                LogBusinessError(_logger, business.Code, business.Status);
             return;
         }
         // 408 (body arrives too slowly) is a transient network failure, not an unreadable body: it stays 500 so the web client can retry and keep its draft.
@@ -77,6 +81,9 @@ public sealed partial class GlobalErrorMiddleware(RequestDelegate next, ILogger<
     [LoggerMessage(Level = LogLevel.Warning, Message = "Business error {Code} (HTTP {Status})")]
     private static partial void LogBusinessError(ILogger logger, string code, int status);
 
+    [LoggerMessage(Level = LogLevel.Error, Message = "Business error {Code} (HTTP {Status}) caused by a failed dependency")]
+    private static partial void LogBusinessServerError(ILogger logger, Exception exception, string code, int status);
+
     [LoggerMessage(Level = LogLevel.Warning, Message = "Unreadable request on {Route} (HTTP {Status}) — mapped to 400 VALIDATION")]
     private static partial void LogUnreadableRequest(ILogger logger, string route, int status);
 
--- a/src/wa.api/Middleware/IdempotencyMiddleware.cs
+++ b/src/wa.api/Middleware/IdempotencyMiddleware.cs
@@ -13,8 +13,8 @@ namespace wa.api.Middleware;
 ///   POST /api/v1/transfers/{id}/send
 ///   POST /api/v1/public/collections/{linkId}/submissions/draft/{draftId}/finalize
 ///
-/// Pipeline position: after IpRateLimiting, before GlobalErrorMiddleware — on replay the cached
-/// response is written directly (bypassing error handling); on miss the full pipeline runs and
+/// Pipeline position: after IpRateLimiting, before SessionMiddleware, the request log and GlobalErrorMiddleware — on replay the
+/// cached response is written directly (bypassing all three); on miss the full pipeline runs and
 /// the resulting status + body are captured for future replays.
 /// </summary>
 /// <param name="next">Next middleware in the pipeline.</param>
--- a/src/wa.api/Program.cs
+++ b/src/wa.api/Program.cs
@@ -23,15 +23,17 @@ var adminGate = AdminGate.FromConfiguration(builder.Configuration);
 app.UseMiddleware<SecurityHeadersMiddleware>(); // TA-9.5: first, so preflight 204s and limiter 429s also carry the headers
 // TA-4.1.6 (T-056-03): allow-list CORS only — configured origins via Wa:Cors:AllowedOrigins, no wildcard, preflight cached 1 h.
 app.UseMiddleware<CorsAllowListMiddleware>();
-app.UseMiddleware<CorrelationMiddleware>(); // FR-056-1: runs before everything else — correlationId present in every log line incl. UseSerilogRequestLogging's per-request INF line
-// Rate limiting sits after correlation so the 429 body gets a correlationId, and BEFORE GlobalError so its empty-body 404 rewrite can't touch the 429 (the limiter short-circuits before routing).
+app.UseMiddleware<CorrelationMiddleware>(); // FR-056-1: runs before everything that logs — correlationId present in every log line incl. UseSerilogRequestLogging's per-request line
+// Rate limiting sits after correlation so the 429 body gets a correlationId, and BEFORE GlobalError so its empty-body 404 rewrite can't touch the 429. The limiter short-circuits: a 429 writes no request log line.
 app.UseIpRateLimiting();
-// T-008-02 (TA-4.1.5): session middleware — after idempotency, before GlobalError so refreshed cookies + error bodies keep correlationId.
+// T-008-02 (TA-4.1.5): session middleware — after idempotency, before GlobalError so refreshed cookies + error bodies keep correlationId. An idempotency replay stops here: no request log line.
 app.UseMiddleware<IdempotencyMiddleware>();
 app.UseMiddleware<SessionMiddleware>(); // TA-9.1: reads wa.session cookie → sets HttpContext.Items['wa.session.userId']; refreshes < 15 d remaining (FR-008-2)
+// TA-10.5: directly outside GlobalError, so the line carries the status the client receives (4xx = Information, 5xx = Error) and never an exception GlobalError has mapped (TA-9.4).
+// Microsoft.* request logging is suppressed to Warning, so this is the only per-request line; RequestPath = route template (/unsubscribe/{token}), never the raw path.
+app.UseSerilogRequestLogging(options => options.GetMessageTemplateProperties = LogRoute.RequestLogProperties);
 app.UseMiddleware<GlobalErrorMiddleware>(); // FR-056-3: every failure → TA-4.1.3 Problem+JSON (business codes keep their status, others 500 INTERNAL)
 app.UseMiddleware<PlanContextMiddleware>(); // FR-020-1 / US-020-01: binds session user → PlanContext (guest → Free); resolution happens on first read
-app.UseSerilogRequestLogging(options => options.GetMessageTemplateProperties = LogRoute.RequestLogProperties); // per-request INF line (Microsoft.* request logging is suppressed to Warning); TA-9.4: RequestPath = route template (/unsubscribe/{token}), never the raw path
 
 // CHORE-code-style-2 (TA-2.1 / TA-2.4): the endpoint groups, registered in the former Program.cs order.
 app.MapSystemEndpoints(app.Environment.IsDevelopment());
```

## Docs close-out (orchestrator, not the Coder)

1. `docs/REPO-FACTS.md` line 82: replace "(`Program.cs:24–33`): Cors → Correlation" with "(`Program.cs:23–36`): SecurityHeaders → Cors → Correlation"; replace "→ GlobalError (business codes" with "→ SerilogRequestLogging → GlobalError (business codes"; replace "→ PlanContext → SerilogRequestLogging." with "→ PlanContext. The request log sits directly outside GlobalError, so it logs the status the client receives; idempotency replays and 429s stop earlier and write no request line."
2. `docs/03-technical-architecture.md` TA-10.5, new bullet after "Levels": "- Request log (API): one line per request that gets past the rate limiter and the idempotency replay, with the status the client receives (4xx Information, 5xx Error), the correlationId and the route template. It carries no mapped exception: the stack of a 500, and the cause of a 5xx business error, is logged once by `GlobalErrorMiddleware`; a 4xx logs code and status only (TA-9.4)."

## 5. Open Questions / Risks

No escalations. Seen while probing, out of scope, candidates for their own issue:

- **Raw path as a hidden property.** ASP.NET Core's request scope puts the raw path in a RequestPath property on every ILogger event (not on the request line). The console sink does not print properties, so nothing leaks today, but a structured sink such as the planned App Insights one would store it, including unsubscribe tokens (TA-9.4).
- **Rate limiter.** Under TestServer a real limiter breach throws "The response headers cannot be modified because the response has already started" after the 429 body is written. Not checked on Kestrel. It is the reason there is no 429 test here; the limiter's position is not touched.
- If the idempotency store fails while saving after a successful handler, the client gets a 500 while the line says 200. The line is written inside Idempotency (D4), today as well.
- Alerts or searches on "responded 500" will show fewer hits after this change; that is the purpose.
