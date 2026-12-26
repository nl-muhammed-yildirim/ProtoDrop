using System.Text;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02: remove a member (AC-040-4), the last-admin guard (EC-040-4) and the re-home count (owner decision 2A).</summary>
public class RemoveOrgMemberHandlerTests
{
    private readonly StubMemberStore _store = new();

    private Task<RemoveOrgMemberResult> Run() =>
        new RemoveOrgMemberHandler(_store, new WaTelemetryReporter(new RecordingLogger(), Encoding.UTF8.GetBytes("k")), TimeProvider.System)
            .Handle(new RemoveOrgMemberCommand(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null), CancellationToken.None);

    [Fact]
    public async Task Done_ReturnsReHomedCount()
    {
        _store.ReHomed = 0;

        var result = await Run();

        Assert.Equal(0, result.ReHomedTransfers);
    }

    [Fact]
    public async Task LastAdmin_Throws()
    {
        _store.RemoveOutcome = OrgMemberOutcome.LastAdmin;

        await Assert.ThrowsAsync<OrgLastAdminException>(Run);
    }

    [Fact]
    public async Task TargetNotFound_IsNotFound()
    {
        _store.RemoveOutcome = OrgMemberOutcome.TargetNotFound;

        await Assert.ThrowsAsync<OrgNotFoundException>(Run);
    }

    [Fact]
    public async Task NonAdmin_IsForbidden()
    {
        _store.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(Run);
    }
}
