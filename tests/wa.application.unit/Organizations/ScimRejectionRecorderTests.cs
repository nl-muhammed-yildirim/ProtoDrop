using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;
using wa.domain.Scim;
using wa.infrastructure.Persistence;

namespace wa.application.unit.Organizations;

/// <summary>T-039-03 (EC-039-3): the rejected-time write is off the response path, throttled per org and best-effort.</summary>
public class ScimRejectionRecorderTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly FakeScimSecretStore _store;
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));
    private readonly ScimRejectionRecorder _recorder;

    public ScimRejectionRecorderTests()
    {
        _store = new FakeScimSecretStore(_orgId);
        _recorder = new ScimRejectionRecorder(_store, _clock, NullLogger<ScimRejectionRecorder>.Instance);
    }

    private Task<Guid?> Reject(string slug) =>
        new AuthenticateScimHandler(_store, new WaTelemetryReporter(new RecordingLogger(), Encoding.UTF8.GetBytes("k")), _clock, _recorder)
            .Handle(new AuthenticateScimCommand(slug, "Bearer wrong"), CancellationToken.None);

    [Fact]
    public async Task KnownAndUnknownSlug_GiveSameResult_WithoutWaitingOnTheStore()
    {
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        _store.OnMarkRejected = () =>
        {
            started.TrySetResult();
            return release.Task;
        };
        await _recorder.StartAsync(CancellationToken.None);

        var known = Reject("acme");
        var unknown = Reject("nope");

        Assert.True(known.IsCompletedSuccessfully);
        Assert.True(unknown.IsCompletedSuccessfully);
        Assert.Null(await known);
        Assert.Null(await unknown);
        await started.Task.WaitAsync(Timeout);
        release.SetResult();
        await _recorder.StopAsync(CancellationToken.None);
        Assert.Equal(1, _store.RejectedCount);
    }

    [Fact]
    public async Task SecondRejection_IsNotQueued_UntilTheIntervalHasPassed()
    {
        await Reject("acme");
        _clock.Advance(ScimSecret.RejectedWriteInterval - TimeSpan.FromSeconds(1));
        await Reject("acme");
        Assert.Equal(1, _recorder.Pending);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await Reject("acme");
        Assert.Equal(2, _recorder.Pending);
        Assert.Equal(0, _store.RejectedCount); // not started: nothing is written on the request path
    }

    [Fact]
    public void FullQueue_DropsTheWrite_WithoutBlockingOrThrowing()
    {
        for (var i = 0; i <= ScimRejectionRecorder.Capacity; i++) _recorder.Record(Guid.NewGuid());

        Assert.Equal(ScimRejectionRecorder.Capacity, _recorder.Pending);
    }

    [Fact]
    public async Task FailedWrite_LeavesTheResultUnchanged_AndTheDrainAlive()
    {
        var attempts = new SemaphoreSlim(0);
        _store.OnMarkRejected = () =>
        {
            attempts.Release();
            return Task.FromException(new InvalidOperationException("db down"));
        };
        await _recorder.StartAsync(CancellationToken.None);

        Assert.Null(await Reject("acme"));
        Assert.True(await attempts.WaitAsync(Timeout));
        _clock.Advance(ScimSecret.RejectedWriteInterval);
        Assert.Null(await Reject("acme"));
        Assert.True(await attempts.WaitAsync(Timeout));

        Assert.False(_recorder.ExecuteTask!.IsCompleted);
        await _recorder.StopAsync(CancellationToken.None);
    }
}
