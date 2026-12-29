using System.Text;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-043-03: archive workspace handler.</summary>
public class ArchiveWorkspaceHandlerTests
{
    private readonly StubMemberStore _members = new();
    private readonly StubWorkspaceStore _workspaces = new();
    private readonly WaTelemetryReporter _telemetry = new(new RecordingLogger(), Encoding.UTF8.GetBytes("k"));
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _wsId = Guid.NewGuid();

    private Task<WorkspaceArchiveResult> Send(string? ip = null) =>
        new ArchiveWorkspaceHandler(_members, _workspaces, _telemetry)
            .Handle(new ArchiveWorkspaceCommand(_orgId, _userId, _wsId, ip), CancellationToken.None);

    [Fact]
    public async Task Archived_ReturnsResult_AndPassesHashedIp()
    {
        _workspaces.Result = new WorkspaceArchiveResult(WorkspaceArchiveOutcome.Archived, 2);

        var result = await Send("203.0.113.7");

        Assert.Equal(2, result.ReHomedMembers);
        Assert.Equal((_orgId, _wsId, _userId), _workspaces.Call);
        Assert.Equal(_telemetry.IpSlot("203.0.113.7"), _workspaces.IpHash);
    }

    [Fact]
    public async Task AlreadyArchived_IsIdempotent()
    {
        _workspaces.Result = new WorkspaceArchiveResult(WorkspaceArchiveOutcome.AlreadyArchived, 0);

        Assert.Equal(WorkspaceArchiveOutcome.AlreadyArchived, (await Send()).Outcome);
    }

    [Fact]
    public async Task NotFound_IsNotFound()
    {
        _workspaces.Result = new WorkspaceArchiveResult(WorkspaceArchiveOutcome.NotFound, 0);

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Send());
    }

    [Fact]
    public async Task General_IsValidationOnWorkspaceId()
    {
        _workspaces.Result = new WorkspaceArchiveResult(WorkspaceArchiveOutcome.General, 0);

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send());
        Assert.Equal("workspaceId", ex.Field);
    }

    [Fact]
    public async Task Member_IsForbidden_BeforeAnyStoreCall()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Send());
        Assert.Null(_workspaces.Call);
    }

    [Fact]
    public async Task NonMember_IsNotFound_BeforeAnyStoreCall()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Send());
        Assert.Null(_workspaces.Call);
    }

    private sealed class StubWorkspaceStore : IWorkspaceStore
    {
        public WorkspaceArchiveResult Result { get; set; } = new(WorkspaceArchiveOutcome.Archived, 0);
        public (Guid Org, Guid Workspace, Guid Actor)? Call { get; private set; }
        public string? IpHash { get; private set; }

        public Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct)
        {
            Call = (orgId, workspaceId, actorId);
            IpHash = ipHash;
            return Task.FromResult(Result);
        }

        public Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, WorkspaceSentTotals>> SumSentByWorkspaceAsync(Guid orgId, DateTime sinceUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceUpdateResult> UpdateAsync(WorkspaceUpdate update, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
    }
}
