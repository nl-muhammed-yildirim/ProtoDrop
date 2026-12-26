using System.Text;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02: change a member's role (US-040-02 AC) and the last-admin guard (EC-040-2).</summary>
public class UpdateOrgMemberHandlerTests
{
    private readonly StubMemberStore _store = new();

    private Task<UpdateOrgMemberResult> Run(string? role) =>
        new UpdateOrgMemberHandler(_store, new WaTelemetryReporter(new RecordingLogger(), Encoding.UTF8.GetBytes("k")))
            .Handle(new UpdateOrgMemberCommand(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), role, "203.0.113.7"), CancellationToken.None);

    [Theory]
    [InlineData("orgAdmin", OrgMemberRole.OrgAdmin)]
    [InlineData("member", OrgMemberRole.Member)]
    public async Task ValidRole_IsPassedToTheStore(string wire, byte expected)
    {
        var result = await Run(wire);

        Assert.Equal(expected, _store.UpdatedRole);
        Assert.Equal(wire, result.Role);
        Assert.NotNull(_store.LastIpHash);
        Assert.NotEqual("203.0.113.7", _store.LastIpHash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("owner")]
    public async Task InvalidRole_ThrowsValidation(string? role)
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(role));

        Assert.Equal("role", ex.Field);
        Assert.Null(_store.UpdatedRole);
    }

    [Fact]
    public async Task LastAdmin_Throws()
    {
        _store.UpdateOutcome = OrgMemberOutcome.LastAdmin;

        await Assert.ThrowsAsync<OrgLastAdminException>(() => Run("member"));
    }

    [Fact]
    public async Task TargetNotFound_IsNotFound()
    {
        _store.UpdateOutcome = OrgMemberOutcome.TargetNotFound;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Run("member"));
    }

    [Fact]
    public async Task Unchanged_StillReturnsTheRole()
    {
        _store.UpdateOutcome = OrgMemberOutcome.Unchanged;

        Assert.Equal("member", (await Run("member")).Role);
    }

    [Fact]
    public async Task NonAdmin_IsForbidden()
    {
        _store.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run("member"));
    }
}
