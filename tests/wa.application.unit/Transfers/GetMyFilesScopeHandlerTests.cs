using wa.application.Limits;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Transfers;
using wa.application.unit.Organizations;
using wa.domain;

namespace wa.application.unit.Transfers;

/// <summary>US-043-04 (FR-043-6, AC-043-3): GetMyFilesScopeHandler — members see their workspace, admins switch.</summary>
public class GetMyFilesScopeHandlerTests
{
    private static readonly DateTime Created = new(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid OrgId = Guid.NewGuid();
    private readonly WorkspaceRow _general = new(Guid.NewGuid(), Workspace.GeneralName, null, "business", Workspace.ActiveStatus, Created);
    private readonly WorkspaceRow _sales = new(Guid.NewGuid(), "Sales", null, "business", Workspace.ActiveStatus, Created);
    private readonly WorkspaceRow _old = new(Guid.NewGuid(), "Archived", null, "business", 1, Created);
    private readonly StubMemberStore _members = new();
    private readonly StubWorkspaces _workspaces = new();
    private readonly StubPlan _plan = new();

    private GetMyFilesScopeHandler NewHandler()
    {
        _workspaces.Rows.AddRange([_old, _sales, _general]);
        return new GetMyFilesScopeHandler(_plan, _members, _workspaces);
    }

    [Fact]
    public async Task Personal_NoFilter_NoOptions()
    {
        _plan.Session = null;

        var scope = await NewHandler().Handle(new GetMyFilesScopeQuery(Guid.NewGuid(), _sales.Id), CancellationToken.None);

        Assert.Null(scope.FilterWorkspaceId);
        Assert.Null(scope.Options);
    }

    [Fact]
    public async Task Member_ForcedToSessionWorkspace_ParamIgnored()
    {
        _members.CallerRole = OrgMemberRole.Member;
        _plan.Session = new SendingWorkspace(_sales.Id, "Sales", OrgId);

        var scope = await NewHandler().Handle(new GetMyFilesScopeQuery(Guid.NewGuid(), _general.Id), CancellationToken.None);

        Assert.Equal(_sales.Id, scope.FilterWorkspaceId);
        Assert.Null(scope.Options);
    }

    [Fact]
    public async Task Admin_Default_All_OptionsGeneralFirst_ArchivedFlagged()
    {
        _plan.Session = new SendingWorkspace(_general.Id, "General", OrgId);

        var scope = await NewHandler().Handle(new GetMyFilesScopeQuery(Guid.NewGuid(), null), CancellationToken.None);

        Assert.Null(scope.FilterWorkspaceId);
        Assert.Equal(["General", "Archived", "Sales"], scope.Options!.Select(o => o.Name));
        Assert.Equal([false, true, false], scope.Options!.Select(o => o.Archived));
    }

    [Fact]
    public async Task Admin_PicksWorkspace()
    {
        _plan.Session = new SendingWorkspace(_general.Id, "General", OrgId);

        var scope = await NewHandler().Handle(new GetMyFilesScopeQuery(Guid.NewGuid(), _sales.Id), CancellationToken.None);

        Assert.Equal(_sales.Id, scope.FilterWorkspaceId);
        Assert.Equal(3, scope.Options!.Count);
    }

    [Fact]
    public async Task Admin_ForeignWorkspace_Throws()
    {
        _plan.Session = new SendingWorkspace(_general.Id, "General", OrgId);

        await Assert.ThrowsAsync<MyFilesWorkspaceInvalidException>(() =>
            NewHandler().Handle(new GetMyFilesScopeQuery(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None));
    }

    private sealed class StubPlan : IPlanContextAccessor
    {
        public SendingWorkspace? Session { get; set; }

        public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<SendingWorkspace?> GetSendingWorkspaceAsync(CancellationToken cancellationToken = default) => Task.FromResult(Session);
    }

    private sealed class StubWorkspaces : IWorkspaceStore
    {
        public List<WorkspaceRow> Rows { get; } = [];

        public Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct) => Task.FromResult<IReadOnlyList<WorkspaceRow>>(Rows.OrderBy(r => r.Name, StringComparer.Ordinal).ToList());
        public Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, WorkspaceSentTotals>> SumSentByWorkspaceAsync(Guid orgId, DateTime sinceUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceUpdateResult> UpdateAsync(WorkspaceUpdate update, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
    }
}
