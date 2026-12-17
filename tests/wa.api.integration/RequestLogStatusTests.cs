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
        factory.Idempotency.Entry = new IdempotencyEntry("key-1", """{"replayed":true}""", 200, DateTime.UtcNow.AddHours(1), DateTime.UtcNow);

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

        public Task<bool> TryClaimAsync(string key, IdempotencyEntry? seen, CancellationToken ct) => Task.FromResult(true);

        public Task ReleaseAsync(string key, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class GatesOn : IFlagResolver
    {
        public Task<T> ResolveFlag<T>(string key, T defaultValue, CancellationToken cancellationToken = default) => Task.FromResult((T)(object)true);
    }
}
