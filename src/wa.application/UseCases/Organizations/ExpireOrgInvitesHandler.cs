using Microsoft.Extensions.Logging;
using wa.application.Telemetry;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>
/// US-040-02 (D-42, TA-6.1): f-org-invite-expire. Closes every open invite whose seven days are over and reports one
/// <c>org_invite_expired</c> event per invite. Accept already refuses an ended invite, so this only closes state.
/// </summary>
/// <param name="store">Claims the window and closes the invites.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="logger">Logger for diagnostics (counts only).</param>
public sealed partial class ExpireOrgInvitesHandler(IOrgInviteExpiryStore store, WaTelemetryReporter telemetry, ILogger<ExpireOrgInvitesHandler> logger)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LockFor = TimeSpan.FromMinutes(10);

    private readonly IOrgInviteExpiryStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly ILogger<ExpireOrgInvitesHandler> _logger = logger;

    /// <summary>Runs one pass.</summary>
    /// <param name="nowUtc">Current UTC time; defines the claim window and the cutoff.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The number of invites closed (0 when the claim was lost).</returns>
    public async Task<int> RunAsync(DateTime nowUtc, CancellationToken ct)
    {
        var windowStart = new DateTime(nowUtc.Ticks - nowUtc.Ticks % Window.Ticks, DateTimeKind.Utc);
        if (!await _store.TryClaimAsync(windowStart, nowUtc + LockFor, ct))
            return 0;

        try
        {
            var closed = await _store.CloseExpiredAsync(nowUtc, ct);
            for (var i = 0; i < closed; i++)
                _telemetry.LogEvent(TelemetryEvents.OrgInviteExpired);
            LogClosed(_logger, closed);
            return closed;
        }
        finally
        {
            await _store.CompleteClaimAsync(windowStart, ct);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "f-org-invite-expire closed {Count} invites")]
    private static partial void LogClosed(ILogger logger, int count);
}
