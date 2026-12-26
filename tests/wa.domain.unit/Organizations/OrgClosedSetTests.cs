using System.Text.Json;
using wa.domain.Errors;
using wa.domain.Telemetry;

namespace wa.domain.unit.Organizations;

/// <summary>US-040-01: closed-set members and constants of the organization slice.</summary>
public class OrgClosedSetTests
{
    [Fact]
    public void OrgSlugTaken_Is409()
    {
        Assert.Equal("ORG_SLUG_TAKEN", ProblemCodes.OrgSlugTaken);
        Assert.Equal(409, ProblemCodes.StatusOf(ProblemCodes.OrgSlugTaken));
        Assert.Equal("Organization slug taken", ProblemCodes.TitleOf(ProblemCodes.OrgSlugTaken));
    }

    [Fact]
    public void OrgCreated_EventType_SerializesAsOrgCreated() =>
        Assert.Equal("\"org.created\"", JsonSerializer.Serialize(EventType.OrgCreated));

    [Fact]
    public void OrgCreated_Telemetry_Value() => Assert.Equal("org_created", TelemetryEvents.OrgCreated);

    [Fact]
    public void Constants_MatchD41()
    {
        Assert.Equal("westeurope", Organization.DefaultRegion);
        Assert.Equal(80, Organization.NameMaxLength);
        Assert.Equal(3, Organization.SlugMinLength);
        Assert.Equal(32, Organization.SlugMaxLength);
        Assert.Equal("General", Workspace.GeneralName);
        Assert.Equal(1, OrgMemberRole.OrgAdmin);
        Assert.Equal("orgAdmin", OrgMemberRole.WireName(OrgMemberRole.OrgAdmin));
        Assert.Equal("business", Plan.BusinessCode);
    }
}
