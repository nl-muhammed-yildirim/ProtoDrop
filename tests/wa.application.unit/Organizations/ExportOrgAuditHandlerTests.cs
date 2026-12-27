using System.Text;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-03 (FR-040-7): the audit export handler.</summary>
public class ExportOrgAuditHandlerTests
{
    private readonly StubMemberStore _members = new();
    private readonly StubAuditStore _audit = new();
    private readonly RecordingLogger _logger = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 5, 6, 12, 0, 0, TimeSpan.Zero));

    private Task<ExportOrgAuditResult> Run(Guid? orgId = null, Guid? userId = null, string? from = null, string? to = null, string? ip = "203.0.113.7") =>
        new ExportOrgAuditHandler(_members, _audit, new WaTelemetryReporter(_logger, Encoding.UTF8.GetBytes("k")), _time)
            .Handle(new ExportOrgAuditQuery(orgId ?? Guid.NewGuid(), userId ?? Guid.NewGuid(), null, null, null, from, to, ip), CancellationToken.None);

    [Fact]
    public async Task NotAMember_IsNotFound_NothingWritten()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Run());

        Assert.Equal(0, _audit.SnapshotCalls);
        Assert.Equal(0, _audit.WriteCalls);
    }

    [Fact]
    public async Task Member_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run());

        Assert.Equal(0, _audit.WriteCalls);
    }

    [Fact]
    public async Task OneOverTheCap_Throws_NoWrite_NoTelemetry()
    {
        _audit.Snapshot = new OrgAuditSnapshot("acme", OrgAuditEntry.ExportMaxRows + 1, 99);

        var ex = await Assert.ThrowsAsync<OrgAuditExportTooLargeException>(() => Run());

        Assert.Equal(10_001, ex.Rows);
        Assert.Equal(0, _audit.WriteCalls);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task ExactlyTheCap_IsAllowed()
    {
        _audit.Snapshot = new OrgAuditSnapshot("acme", OrgAuditEntry.ExportMaxRows, 99);

        await Run();

        Assert.Equal(1, _audit.WriteCalls);
    }

    [Fact]
    public async Task WritesTheSelfAuditRow_WithHashedIp_AndRowsDetail()
    {
        var org = Guid.NewGuid();
        var user = Guid.NewGuid();
        _audit.Snapshot = new OrgAuditSnapshot("acme", 3, 55);

        await Run(org, user, from: "2026-03-01", to: "2026-03-04");

        var w = _audit.Written!;
        Assert.Equal(org, w.OrgId);
        Assert.Equal(user, w.ActorId);
        Assert.Equal(OrgAuditEntry.AuditExportedAction, w.Action);
        Assert.Equal(OrgAuditEntry.OrganizationEntityType, w.EntityType);
        Assert.Equal(org, w.EntityId);
        Assert.NotNull(w.IpHash);
        Assert.NotEqual("203.0.113.7", w.IpHash);
        Assert.Equal("{\"rows\":3,\"from\":\"2026-03-01\",\"to\":\"2026-03-04\"}", w.DetailsJson);
    }

    [Fact]
    public async Task NoIp_NullHash()
    {
        await Run(ip: null);

        Assert.Null(_audit.Written!.IpHash);
    }

    [Fact]
    public async Task Telemetry_RowCountOnly()
    {
        _audit.Snapshot = new OrgAuditSnapshot("acme", 3, 55);

        await Run();

        Assert.Equal("org_audit_export 3 rows", Assert.Single(_logger.Entries).RenderedText);
    }

    [Fact]
    public async Task FileName_WithBounds()
    {
        var r = await Run(from: "2026-03-01", to: "2026-03-04");

        Assert.Equal("audit-acme-2026-03-01_2026-03-04.csv", r.FileName);
    }

    [Fact]
    public async Task FileName_WithoutBounds_UsesStartAndToday()
    {
        var r = await Run();

        Assert.Equal("audit-acme-start_2026-05-06.csv", r.FileName);
    }

    [Fact]
    public async Task Stream_IsBoundedBySnapshotMaxId_AndCap()
    {
        _audit.Snapshot = new OrgAuditSnapshot("acme", 1, 55);
        _audit.Rows = [StubAuditStore.Row(55)];

        var r = await Run();
        var rows = new List<OrgAuditRow>();
        await foreach (var row in r.Stream) rows.Add(row);

        Assert.Single(rows);
        Assert.Equal(55, _audit.LastMaxId);
        Assert.Equal(OrgAuditEntry.ExportMaxRows, _audit.LastTake);
    }
}
