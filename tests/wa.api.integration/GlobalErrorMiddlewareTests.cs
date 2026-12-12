using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using wa.api.Middleware;

namespace wa.api.integration;

/// <summary>CHORE-bad-request-body (#906, TA-4.1.3 / TA-9.4): the middleware's split between an unreadable request and a real 500. Pure middleware test (no host, no containers).</summary>
public class GlobalErrorMiddlewareTests
{
    private const string Marker = "MARKER7f3a";

    private readonly RecordingLogger _logger = new();

    private async Task<(int Status, string Body)> RunAsync(RequestDelegate next)
    {
        var context = new DefaultHttpContext();
        using var body = new MemoryStream();
        context.Response.Body = body;
        await new GlobalErrorMiddleware(next, _logger).InvokeAsync(context);
        return (context.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
    }

    private static string? CodeOf(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("code").GetString();
    }

    private void AssertWarningWithoutException()
    {
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Null(entry.Exception); // TA-9.4: the parser text can quote the body
        Assert.DoesNotContain(Marker, entry.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(413)] // Kestrel: body over the size limit while a hand-parsed endpoint reads it
    public async Task BadHttpRequestException_Returns400Validation_WarningOnly(int status)
    {
        var (actual, body) = await RunAsync(_ => throw new BadHttpRequestException(Marker, status, new JsonException(Marker)));

        Assert.Equal(400, actual);
        Assert.Equal("VALIDATION", CodeOf(body));
        Assert.DoesNotContain(Marker, body, StringComparison.Ordinal);
        AssertWarningWithoutException();
    }

    [Fact]
    public async Task BadHttpRequestException_408_StaysInternal500_LoggedAsError() // transient: the web client retries 408/5xx and keeps the draft
    {
        var thrown = new BadHttpRequestException(Marker, 408);

        var (actual, body) = await RunAsync(_ => throw thrown);

        Assert.Equal(500, actual);
        Assert.Equal("INTERNAL", CodeOf(body));
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(thrown, entry.Exception);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(413)]
    [InlineData(415)]
    public async Task BareStatus_Returns400Validation_WarningOnly(int status)
    {
        var (actual, body) = await RunAsync(context =>
        {
            context.Response.StatusCode = status;
            return Task.CompletedTask;
        });

        Assert.Equal(400, actual);
        Assert.Equal("VALIDATION", CodeOf(body));
        AssertWarningWithoutException();
    }

    [Theory]
    [InlineData(400)]
    [InlineData(415)]
    public async Task StatusWithABody_IsUntouched(int status)
    {
        var (actual, body) = await RunAsync(async context =>
        {
            context.Response.StatusCode = status;
            await context.Response.WriteAsync("own body");
        });

        Assert.Equal(status, actual);
        Assert.Equal("own body", body);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task JsonException_StaysInternal500_LoggedAsError() // AC-4
    {
        var thrown = new JsonException("broken stored data");

        var (actual, body) = await RunAsync(_ => throw thrown);

        Assert.Equal(500, actual);
        Assert.Equal("INTERNAL", CodeOf(body));
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(thrown, entry.Exception);
    }

    private sealed class RecordingLogger : ILogger<GlobalErrorMiddleware>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }
}
