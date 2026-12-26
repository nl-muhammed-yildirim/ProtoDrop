using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02: f-org-invite-expire (D-42) - JobRun claim, one org_invite_expired per closed invite.</summary>
public class ExpireOrgInvitesHandlerTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 12, 7, 30, DateTimeKind.Utc);

    private readonly Store _store = new();
    private readonly RecordingLogger _log = new();

    private Task<int> Run() =>
        new ExpireOrgInvitesHandler(_store, new WaTelemetryReporter(_log, Encoding.UTF8.GetBytes("k")), NullLogger<ExpireOrgInvitesHandler>.Instance)
            .RunAsync(Now, CancellationToken.None);

    [Fact]
    public async Task ClaimLost_DoesNothing()
    {
        _store.Claim = false;

        Assert.Equal(0, await Run());

        Assert.False(_store.Closed);
        Assert.False(_store.Completed);
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task ClosesInvites_OneTelemetryEventEach_AndCompletesTheClaim()
    {
        _store.ToClose = 3;

        Assert.Equal(3, await Run());

        Assert.Equal(3, _log.Entries.Count(e => e.RenderedText == "org_invite_expired"));
        Assert.True(_store.Completed);
        Assert.Equal(new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc), _store.Window); // 15-minute window start
    }

    [Fact]
    public async Task NothingToClose_EmitsNothing_ButCompletesTheClaim()
    {
        Assert.Equal(0, await Run());

        Assert.Empty(_log.Entries);
        Assert.True(_store.Completed);
    }

    private sealed class Store : IOrgInviteExpiryStore
    {
        public bool Claim { get; set; } = true;
        public int ToClose { get; set; }
        public bool Closed { get; private set; }
        public bool Completed { get; private set; }
        public DateTime? Window { get; private set; }

        public Task<bool> TryClaimAsync(DateTime windowStart, DateTime lockUntil, CancellationToken ct)
        {
            Window = windowStart;
            return Task.FromResult(Claim);
        }

        public Task<int> CloseExpiredAsync(DateTime nowUtc, CancellationToken ct)
        {
            Closed = true;
            return Task.FromResult(ToClose);
        }

        public Task CompleteClaimAsync(DateTime windowStart, CancellationToken ct)
        {
            Completed = true;
            return Task.CompletedTask;
        }
    }
}
