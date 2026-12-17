using System.Net;
using System.Text;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;

namespace wa.api.integration;

/// <summary>
/// CHORE-bad-request-body (#906, TA-4.1.3): a request the API cannot read answers 400 VALIDATION in every environment.
/// Real host, no containers: every case ends before the database, or at the fake sender.
/// </summary>
public class UnreadableBodyTests
{
    private const string Marker = "MARKER7f3a"; // part of the sent bodies; must never come back
    private const string Id = "0f8fad5bd9cb469fa16570867728950e";
    private const string DraftPath = "/api/v1/transfers/draft";
    private const string LoginPath = "/api/v1/auth/login";
    private const string ReopenPath = $"/api/v1/collections/{Id}/reopen";
    private const string FinalizePath = $"/api/v1/transfers/draft/{Id}/finalize";
    private const string SendPath = $"/api/v1/transfers/{Id}/send";
    private const string UnlockPath = "/api/v1/public/transfers/abcd2345/unlock";
    private const string SubmissionDraftPath = "/api/v1/public/collections/abcd2345/submissions/draft";
    private const string SubmissionFinalizePath = $"{SubmissionDraftPath}/{Id}/finalize";
    private const string ValidFiles = $$"""{"files":[{"fileId":"{{Id}}","name":"a.txt","sizeBytes":1}]}""";

    // Same values as HealthFailureTests: Program.cs reads them while the host is built. No container listens there and none is needed.
    static UnreadableBodyTests()
    {
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", "http://127.0.0.1:10000/devstoreaccount1");
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==");
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", "test-jwt-secret");
    }

    /// <summary>Path and body (null = no body) of every case; each one runs as Development and as Production.</summary>
    public static TheoryData<string, string, string?> UnreadableBodies()
    {
        (string Path, string? Body)[] cases =
        [
            // Typed parameters (AC-1): malformed JSON, literal quoted by the parser message, wrong type, missing required body.
            (DraftPath, $$"""{"files":[{{Marker}}"""),
            (DraftPath, $"t{Marker}"),
            (DraftPath, $$"""{"files":"{{Marker}}"}"""),
            (DraftPath, null),
            (DraftPath, "null"),
            (LoginPath, $$"""{"email":{{Marker}}"""),
            (LoginPath, """{"email":5}"""),
            (LoginPath, null),
            (ReopenPath, """{"dueAt": 5}"""),
            (ReopenPath, $$"""{"dueAt": {{Marker}}"""),
            // Hand-parsed bodies (AC-5).
            (FinalizePath, $"t{Marker}"),
            (FinalizePath, null),
            (FinalizePath, "[]"),
            (FinalizePath, "{}"),
            (FinalizePath, $$"""{"files":"{{Marker}}"}"""),
            (FinalizePath, """{"files":[{"fileId":null,"name":"a","sizeBytes":1}]}"""),
            (FinalizePath, $$"""{"files":[{"fileId":"{{Marker}}","name":"a","sizeBytes":1}]}"""),
            (FinalizePath, """{"files":[{"fileId":"{0x100000000000,0,0,{0,0,0,0,0,0,0,0}}","name":"a","sizeBytes":1}]}"""),
            (FinalizePath, $$"""{"files":[{"fileId":"{{Id}}","name":null,"sizeBytes":1}]}"""),
            (FinalizePath, $$"""{"files":[{"fileId":"{{Id}}","name":"a","sizeBytes":99999999999999999999}]}"""),
            (FinalizePath, $$"""{"files":[{"fileId":"{{Id}}","name":"a","sizeBytes":1,"retries":3000000000}]}"""),
            (SendPath, $"t{Marker}"),
            (SendPath, null),
            (SendPath, "[]"),
            (SendPath, $$"""{"emails":"{{Marker}}"}"""),
            (SendPath, """{"password":5}"""),
            (UnlockPath, $"t{Marker}"),
            (UnlockPath, "[]"),
            (UnlockPath, """{"password":5}"""),
            (SubmissionFinalizePath, $"t{Marker}"),
            (SubmissionFinalizePath, null),
            (SubmissionFinalizePath, $$"""{"files":[{"fileId":"{{Id}}","name":null,"sizeBytes":1}]}"""),
        ];

        var data = new TheoryData<string, string, string?>();
        foreach (var environment in new[] { "Development", "Production" })
        {
            foreach (var (path, body) in cases)
                data.Add(environment, path, body);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(UnreadableBodies))]
    public async Task UnreadableBody_Returns400Validation_WithoutBodyOrParserText(string environment, string path, string? body) // AC-1, AC-2, AC-3, AC-5
    {
        using var factory = new TestFactory(environment);
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(path, Json(body));

        await AssertValidationAsync(response);
        Assert.Null(factory.Sender.LastRequest); // no handler ran, so nothing was written
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task UnbindableRouteValueAndContentType_Return400Validation(string environment)
    {
        using var factory = new TestFactory(environment);
        using var client = factory.CreateClient();

        using var badId = await client.GetAsync($"/api/v1/transfers/{Marker}");
        await AssertValidationAsync(badId);
        using var badType = await client.PostAsync(DraftPath, new StringContent(Marker, Encoding.UTF8, "text/plain"));
        await AssertValidationAsync(badType); // 415 from routing: the closed code list has one status per code
    }

    [Theory]
    [InlineData(FinalizePath)]
    [InlineData(SendPath)]
    public async Task UnreadableBody_WithIdempotencyKey_IsNotStored(string path) // TA-4.1.5: only 2xx is replayed
    {
        using var factory = new TestFactory("Production");
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Json($"t{Marker}") };
        request.Headers.Add("Idempotency-Key", "bad-body-key");

        using var response = await client.SendAsync(request);

        await AssertValidationAsync(response);
        Assert.Equal(0, factory.Idempotency.Saves);
        Assert.Equal(1, factory.Idempotency.Releases); // the claim is released so a retry can run
    }

    [Theory]
    [InlineData(FinalizePath, ValidFiles)]
    [InlineData(SendPath, "{}")]
    [InlineData(UnlockPath, """{"password":"x"}""")]
    [InlineData(SubmissionFinalizePath, ValidFiles)]
    [InlineData(DraftPath, """{"files":[]}""")]
    public async Task JsonExceptionBelowTheParse_StaysInternal500(string path, string body) // AC-4: the fake sender throws JsonException
    {
        using var factory = new TestFactory("Production");
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(path, Json(body));

        Assert.NotNull(factory.Sender.LastRequest);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("INTERNAL", doc.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task OptionalBody_Absent_StillReachesTheHandler(string environment)
    {
        using var factory = new TestFactory(environment);
        using var client = factory.CreateClient();

        using var unlock = await client.PostAsync(UnlockPath, Json(null));
        Assert.Null(Assert.IsType<UnlockTransferCommand>(factory.Sender.LastRequest).Password);
        using var draft = await client.PostAsync(SubmissionDraftPath, Json(null));
        Assert.Empty(Assert.IsType<CreateSubmissionDraftCommand>(factory.Sender.LastRequest).Files);
    }

    private static StringContent? Json(string? body) => body is null ? null : new StringContent(body, Encoding.UTF8, "application/json");

    private static async Task AssertValidationAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        Assert.Equal(["type", "title", "status", "code", "details", "correlationId"], root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("https://example.com/errors/validation", root.GetProperty("type").GetString());
        Assert.Equal("Validation failed", root.GetProperty("title").GetString());
        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.Equal("VALIDATION", root.GetProperty("code").GetString());
        Assert.Equal("The request body or a request parameter is missing or malformed.", root.GetProperty("details").GetString()); // constant: no body, parser or type text
        Assert.Matches("^[0-9a-f]{8}$", root.GetProperty("correlationId").GetString());
        Assert.DoesNotContain(Marker, text, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class TestFactory(string environment) : WebApplicationFactory<Program>
    {
        public RecordingSender Sender { get; } = new();
        public CountingIdempotencyStore Idempotency { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ISender>();
                services.AddSingleton<ISender>(Sender);
                services.RemoveAll<IIdempotencyStore>();
                services.AddSingleton<IIdempotencyStore>(Idempotency);
                services.RemoveAll<IFlagResolver>(); // feature.collect on, without a database
                services.AddSingleton<IFlagResolver, GatesOn>();
            });
        }
    }

    /// <summary>Records the request a handler would get, then fails like broken stored data would.</summary>
    private sealed class RecordingSender : ISender
    {
        public object? LastRequest { get; private set; }

        public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) => throw Record(request);

        public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default) where TRequest : IRequest => throw Record(request);

        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => throw Record(request);

        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw Record(request);

        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) => throw Record(request);

        private JsonException Record(object request)
        {
            LastRequest = request;
            return new JsonException("broken stored data");
        }
    }

    private sealed class CountingIdempotencyStore : IIdempotencyStore
    {
        public int Saves { get; private set; }
        public int Releases { get; private set; }

        public Task<IdempotencyEntry?> FindAsync(string key, CancellationToken ct) => Task.FromResult<IdempotencyEntry?>(null);

        public Task<bool> TryClaimAsync(string key, IdempotencyEntry? seen, CancellationToken ct) => Task.FromResult(true);

        public Task ReleaseAsync(string key, CancellationToken ct)
        {
            Releases++;
            return Task.CompletedTask;
        }

        public Task SaveAsync(string key, string resultJson, int statusCode, CancellationToken ct)
        {
            Saves++;
            return Task.CompletedTask;
        }
    }

    private sealed class GatesOn : IFlagResolver
    {
        public Task<T> ResolveFlag<T>(string key, T defaultValue, CancellationToken cancellationToken = default) => Task.FromResult((T)(object)true);
    }
}
