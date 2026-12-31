using wa.application.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>US-039-03: emits the <c>scim.last_sync_age_seconds</c> metric for every organization with an active secret and a known last sync. Called by the f-expire timer.</summary>
/// <param name="store">Persistence port for the secret state.</param>
/// <param name="telemetry">Emits the metric.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class ReportScimSyncAgeHandler(IScimSecretStore store, WaTelemetryReporter telemetry, TimeProvider timeProvider)
{
    private readonly IScimSecretStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <summary>Reads the ages and emits one metric line per organization.</summary>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of organizations reported.</returns>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var ages = await _store.ListSyncAgesAsync(ct);
        foreach (var a in ages) _telemetry.ScimLastSyncAgeSeconds(a.OrgSlug, (long)Math.Max(0, (now - a.LastSyncAtUtc).TotalSeconds));
        return ages.Count;
    }
}
