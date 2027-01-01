using System.Text.Json;
using wa.domain.Errors;
using wa.domain.Telemetry;

namespace wa.domain.unit.Sso;

/// <summary>US-038-02: closed-set members and constants of the SSO member sign-in slice.</summary>
public class SsoClosedSetTests
{
    [Fact]
    public void SsoLogin_EventType_SerializesAsWireName() =>
        Assert.Equal("\"sso.login\"", JsonSerializer.Serialize(EventType.SsoLogin));

    [Fact]
    public void SsoLogin_IsTheThirtiethMember() => Assert.Equal(EventType.SsoLogin, Enum.GetValues<EventType>()[29]);

    [Fact]
    public void Telemetry_Values()
    {
        Assert.Equal("sso_login", TelemetryEvents.SsoLogin);
        Assert.Equal("sso_login_failed", TelemetryEvents.SsoLoginFailed);
        Assert.True(TelemetryEvents.IsEvent(TelemetryEvents.SsoLogin));
        Assert.True(TelemetryEvents.IsEvent(TelemetryEvents.SsoLoginFailed));
    }

    [Fact]
    public void SsoEnforced_Is403_AndWireValue()
    {
        Assert.Equal("SSO_ENFORCED", ProblemCodes.SsoEnforced);
        Assert.Equal(403, ProblemCodes.StatusOf(ProblemCodes.SsoEnforced));
    }

    [Fact]
    public void ExternalIdMaxLength_Is256() => Assert.Equal(256, AppUser.ExternalIdMaxLength);
}
