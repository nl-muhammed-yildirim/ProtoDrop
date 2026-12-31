using wa.domain.Errors;
using wa.domain.Telemetry;

namespace wa.domain.unit.Scim;

/// <summary>US-039-03 (EC-039-3, ADR-028): the SCIM closed-set members.</summary>
public class ScimProblemCodeTests
{
    [Fact]
    public void ScimUnauthorized_Is401_WithTitle()
    {
        Assert.Equal("SCIM_UNAUTHORIZED", ProblemCodes.ScimUnauthorized);
        Assert.Equal(401, ProblemCodes.StatusOf(ProblemCodes.ScimUnauthorized));
        Assert.Equal("SCIM secret not accepted", ProblemCodes.TitleOf(ProblemCodes.ScimUnauthorized));
    }

    [Fact]
    public void Telemetry_Names()
    {
        Assert.Equal("scim_sync_failed", TelemetryEvents.ScimSyncFailed);
        Assert.True(TelemetryEvents.IsEvent(TelemetryEvents.ScimSyncFailed));
        Assert.Equal("scim.last_sync_age_seconds", TelemetryEvents.ScimLastSyncAgeSeconds);
        Assert.False(TelemetryEvents.IsEvent(TelemetryEvents.ScimLastSyncAgeSeconds));
    }
}
