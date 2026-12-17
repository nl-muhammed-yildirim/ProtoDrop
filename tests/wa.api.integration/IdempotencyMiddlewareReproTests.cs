using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using wa.api.Middleware;
using wa.application.Ports;

namespace wa.api.integration;

/// <summary>
/// #863 reproduction: idempotency gaps around the finalize/send retry path. Middleware-level facts over
/// <see cref="DefaultHttpContext"/> and a fake <see cref="IIdempotencyStore"/> - no containers, no Docker.
/// Every test asserts the CORRECT behaviour.
/// </summary>
public class IdempotencyMiddlewareReproTests
{
    private const string FinalizePath = "/api/v1/transfers/draft/d1/finalize";
    private const string SendPath = "/api/v1/transfers/t1/send";
    private const string WireFinalize = "{\"id\":\"aa\",\"linkId\":\"ABCD1234\",\"status\":\"Draft\"}";
    private const string WireSend = "{\"id\":\"aa\",\"status\":\"Active\"}";

    private static IdempotencyMiddleware NewMiddleware(RequestDelegate next, IIdempotencyStore store) =>
        new(next, store, NullLogger<IdempotencyMiddleware>.Instance, TimeProvider.System);

    private static DefaultHttpContext NewContext(string path, string key, CancellationToken aborted = default)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = "POST";
        ctx.Request.Path = path;
        ctx.Request.Headers["Idempotency-Key"] = key;
        ctx.Response.Body = new MemoryStream();
        ctx.RequestAborted = aborted;
        return ctx;
    }

    private static string BodyOf(DefaultHttpContext ctx)
    {
        ctx.Response.Body.Position = 0;
        return new StreamReader(ctx.Response.Body, Encoding.UTF8).ReadToEnd();
    }

    [Fact]
    public async Task Finalize_ClientGoneAfterCommit_RetryReplaysWireForm()
    {
        var store = new FakeStore();
        using var cts = new CancellationTokenSource();
        var calls = 0;

        // First request: handler commits (writes its OWN row in wire form, 201, in its transaction), endpoint answers the same body, then the client goes away.
        async Task Next(HttpContext c)
        {
            calls++;
            store.Rows["k1"] = new IdempotencyEntry("k1", WireFinalize, 201, DateTime.UtcNow.AddHours(24), DateTime.UtcNow);
            c.Response.StatusCode = 201;
            await c.Response.WriteAsync(WireFinalize);
            await cts.CancelAsync();
        }

        var first = NewContext(FinalizePath, "k1", cts.Token);
        try { await NewMiddleware(Next, store).InvokeAsync(first); } catch (OperationCanceledException) { }

        var retry = NewContext(FinalizePath, "k1");
        await NewMiddleware(Next, store).InvokeAsync(retry);

        Assert.Equal(201, retry.Response.StatusCode);
        using var doc = JsonDocument.Parse(BodyOf(retry));
        Assert.True(doc.RootElement.TryGetProperty("id", out _), "replayed finalize body lacks camelCase 'id'");
        Assert.True(doc.RootElement.TryGetProperty("linkId", out _), "replayed finalize body lacks camelCase 'linkId'");
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Send_ClientGoneAfterCommit_RetryReturnsSame201Body()
    {
        var store = new FakeStore();
        using var cts = new CancellationTokenSource();
        var calls = 0;

        // First request commits the send, client goes away. A second handler run would throw (transfer no longer Draft -> 500).
        async Task Next(HttpContext c)
        {
            calls++;
            if (calls > 1) throw new InvalidOperationException("Transfer already sent (status=1).");
            c.Response.StatusCode = 201;
            await c.Response.WriteAsync(WireSend);
            await cts.CancelAsync();
        }

        var first = NewContext(SendPath, "k2", cts.Token);
        try { await NewMiddleware(Next, store).InvokeAsync(first); } catch (OperationCanceledException) { }

        var retry = NewContext(SendPath, "k2");
        await NewMiddleware(Next, store).InvokeAsync(retry);

        Assert.Equal(201, retry.Response.StatusCode);
        Assert.Equal(WireSend, BodyOf(retry));
    }

    [Fact]
    public async Task SameKeyConcurrent_SecondRequestDoesNotRunHandlerAgain()
    {
        var store = new FakeStore();
        var gate = new TaskCompletionSource();
        var calls = 0;

        async Task Next(HttpContext c)
        {
            Interlocked.Increment(ref calls);
            await gate.Task;
            c.Response.StatusCode = 201;
            await c.Response.WriteAsync(WireSend);
        }

        var mw = NewMiddleware(Next, store);
        var a = NewContext(SendPath, "k3");
        var b = NewContext(SendPath, "k3");
        var ta = mw.InvokeAsync(a);
        await Task.Delay(100); // first request is parked inside the handler
        var tb = mw.InvokeAsync(b);
        await Task.Delay(300);
        var secondRanHandler = Volatile.Read(ref calls) > 1;
        gate.SetResult();
        await Task.WhenAll(ta, tb);

        Assert.False(secondRanHandler, "second same-key request ran the handler while the first was in flight");
        Assert.True(b.Response.StatusCode is 201 or >= 500, $"second request got {b.Response.StatusCode}");
    }

    [Fact]
    public async Task NonSuccess_ReleasesClaim_RetryRunsHandlerAgain()
    {
        var store = new FakeStore();
        var calls = 0;

        async Task Next(HttpContext c)
        {
            calls++;
            c.Response.StatusCode = calls == 1 ? 422 : 201;
            await c.Response.WriteAsync(WireSend);
        }

        var first = NewContext(SendPath, "k4");
        await NewMiddleware(Next, store).InvokeAsync(first);
        Assert.Equal(422, first.Response.StatusCode);
        Assert.False(store.Rows.ContainsKey("k4"), "claim was not released after a non-2xx");

        var retry = NewContext(SendPath, "k4");
        await NewMiddleware(Next, store).InvokeAsync(retry);
        Assert.Equal(201, retry.Response.StatusCode);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task HandlerThrows_ReleasesClaim()
    {
        var store = new FakeStore();

        static Task Next(HttpContext c) => throw new InvalidOperationException("boom");

        var ctx = NewContext(SendPath, "k5");
        await Assert.ThrowsAsync<InvalidOperationException>(() => NewMiddleware(Next, store).InvokeAsync(ctx));
        Assert.False(store.Rows.ContainsKey("k5"), "claim was not released after an exception");
    }

    [Fact]
    public async Task CommittedThenFailed_KeepsCompletedRow_RetryReplays()
    {
        var store = new FakeStore();
        var calls = 0;

        async Task Next(HttpContext c)
        {
            calls++;
            // The handler commits its completed wire row, then something later fails.
            store.Rows["k6"] = new IdempotencyEntry("k6", WireSend, 201, DateTime.UtcNow.AddHours(24), DateTime.UtcNow);
            c.Response.StatusCode = 500;
            await c.Response.WriteAsync("{}");
        }

        var first = NewContext(SendPath, "k6");
        await NewMiddleware(Next, store).InvokeAsync(first);
        Assert.Equal(500, first.Response.StatusCode);

        var retry = NewContext(SendPath, "k6");
        await NewMiddleware(Next, store).InvokeAsync(retry);
        Assert.Equal(201, retry.Response.StatusCode);
        Assert.Equal(WireSend, BodyOf(retry));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task StalePendingRow_IsTakenOver()
    {
        var store = new FakeStore();
        var stale = DateTime.UtcNow.AddMinutes(-11);
        store.Rows["k7"] = new IdempotencyEntry("k7", null, 0, stale.AddHours(24), stale);
        var calls = 0;

        async Task Next(HttpContext c)
        {
            calls++;
            c.Response.StatusCode = 201;
            await c.Response.WriteAsync(WireSend);
        }

        var ctx = NewContext(SendPath, "k7");
        await NewMiddleware(Next, store).InvokeAsync(ctx);

        Assert.Equal(1, calls);
        Assert.Equal(201, ctx.Response.StatusCode);
        Assert.Equal(WireSend, store.Rows["k7"].ResultJson);
    }

    [Fact]
    public async Task FreshPendingRow_PastWaitLimit_Answers500Internal_HandlerNotRun()
    {
        var store = new FakeStore();
        store.Rows["k8"] = new IdempotencyEntry("k8", null, 0, DateTime.UtcNow.AddHours(24), DateTime.UtcNow);
        var calls = 0;

        Task Next(HttpContext c)
        {
            calls++;
            return Task.CompletedTask;
        }

        var mw = new IdempotencyMiddleware(Next, store, NullLogger<IdempotencyMiddleware>.Instance, new StepClock());
        var ctx = NewContext(SendPath, "k8");
        await mw.InvokeAsync(ctx);

        Assert.Equal(500, ctx.Response.StatusCode);
        using var doc = JsonDocument.Parse(BodyOf(ctx));
        Assert.Equal("INTERNAL", doc.RootElement.GetProperty("code").GetString());
        Assert.Equal(0, calls);
    }

    /// <summary>Clock that moves one second forward per read, so the wait limit passes without real waiting.</summary>
    private sealed class StepClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow()
        {
            _now = _now.AddSeconds(1);
            return _now;
        }
    }

    private sealed class FakeStore : IIdempotencyStore
    {
        public Dictionary<string, IdempotencyEntry> Rows { get; } = [];
        private readonly object _gate = new();

        public Task<IdempotencyEntry?> FindAsync(string key, CancellationToken ct)
        {
            lock (_gate) return Task.FromResult(Rows.TryGetValue(key, out var e) ? e : null);
        }

        public Task SaveAsync(string key, string resultJson, int statusCode, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); // like EF: a cancelled token aborts the write
            lock (_gate) Rows[key] = new IdempotencyEntry(key, resultJson, statusCode, DateTime.UtcNow.AddHours(24), DateTime.UtcNow);
            return Task.CompletedTask;
        }

        public Task<bool> TryClaimAsync(string key, IdempotencyEntry? seen, CancellationToken ct)
        {
            lock (_gate)
            {
                var now = DateTime.UtcNow;
                if (seen is null)
                {
                    if (Rows.ContainsKey(key)) return Task.FromResult(false);
                }
                else if (!Rows.TryGetValue(key, out var current) || current.CreatedAtUtc != seen.CreatedAtUtc || !(current.IsPending || current.ExpiresAtUtc <= now))
                {
                    return Task.FromResult(false);
                }

                Rows[key] = new IdempotencyEntry(key, null, 0, now.AddHours(24), now);
                return Task.FromResult(true);
            }
        }

        public Task ReleaseAsync(string key, CancellationToken ct)
        {
            lock (_gate)
            {
                if (Rows.TryGetValue(key, out var e) && e.IsPending) Rows.Remove(key);
            }

            return Task.CompletedTask;
        }
    }
}
