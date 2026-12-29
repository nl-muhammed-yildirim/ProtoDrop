using System.Text;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-043-03: assign workspace member handler.</summary>
public class AssignWorkspaceMemberHandlerTests
{
    private readonly StubMemberStore _members = new();
    private readonly StubWorkspaceStore _workspaces = new();
    private readonly WaTelemetryReporter _telemetry = new(new RecordingLogger(), Encoding.UTF8.GetBytes("k"));
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _actorId = Guid.NewGuid();
    private readonly Guid _wsId = Guid.NewGuid();
    private readonly Guid _targetId = Guid.NewGuid();

    private Task<WorkspaceAssignResult> Send(string? ip = null) =>
        new AssignWorkspaceMemberHandler(_members, _workspaces, _telemetry)
            .Handle(new AssignWorkspaceMemberCommand(_orgId, _actorId, _wsId, _targetId, ip), CancellationToken.None);

    [Theory]
    [InlineData(WorkspaceAssignOutcome.Assigned)]
    [InlineData(WorkspaceAssignOutcome.Unchanged)]
    public async Task AssignedOrUnchanged_ReturnsResult_AndPassesHashedIp(WorkspaceAssignOutcome outcome)
    {
        _workspaces.Result = new WorkspaceAssignResult(outcome, "Marketing");

        var result = await Send("203.0.113.7");

        Assert.Equal("Marketing", result.WorkspaceName);
        Assert.Equal((_orgId, _wsId, _targetId, _actorId), _workspaces.Call);
        Assert.Equal(_telemetry.IpSlot("203.0.113.7"), _workspaces.IpHash);
    }

    [Theory]
    [InlineData(WorkspaceAssignOutcome.WorkspaceNotFound)]
    [InlineData(WorkspaceAssignOutcome.MemberNotFound)]
    public async Task UnknownWorkspaceOrMember_IsNotFound(WorkspaceAssignOutcome outcome)
    {
        _workspaces.Result = new WorkspaceAssignResult(outcome, null);

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Send());
    }

    [Fact]
    public async Task Archived_IsValidationOnWorkspaceId()
    {
        _workspaces.Result = new WorkspaceAssignResult(WorkspaceAssignOutcome.WorkspaceArchived, "Old");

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
        public WorkspaceAssignResult Result { get; set; } = new(WorkspaceAssignOutcome.Assigned, "Marketing");
        public (Guid Org, Guid Workspace, Guid Target, Guid Actor)? Call { get; private set; }
        public string? IpHash { get; private set; }

        public Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct)
        {
            Call = (orgId, workspaceId, targetUserId, actorId);
            IpHash = ipHash;
            return Task.FromResult(Result);
        }

        public Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, WorkspaceSentTotals>> SumSentByWorkspaceAsync(Guid orgId, DateTime sinceUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceUpdateResult> UpdateAsync(WorkspaceUpdate update, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
    }
}
