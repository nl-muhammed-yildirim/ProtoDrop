using System.Text;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-043-02: edit workspace handler (endpoint 69).</summary>
public class UpdateWorkspaceHandlerTests
{
    private readonly StubMemberStore _members = new();
    private readonly StubWorkspaceStore _workspaces = new();
    private readonly WaTelemetryReporter _telemetry = new(new RecordingLogger(), Encoding.UTF8.GetBytes("k"));
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _wsId = Guid.NewGuid();

    private Task<WorkspaceUpdateResult> Send(string? name = null, string? plan = null, string? limits = null, string? ip = null) =>
        new UpdateWorkspaceHandler(_members, _workspaces, _telemetry)
            .Handle(new UpdateWorkspaceCommand(_orgId, _userId, _wsId, name, plan, limits, ip), CancellationToken.None);

    [Fact]
    public async Task Member_IsForbidden_BeforeAnyStoreCall()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Send(name: "x"));
        Assert.Null(_workspaces.Update);
    }

    [Fact]
    public async Task NonMember_IsNotFound_BeforeAnyStoreCall()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Send(name: "x"));
        Assert.Null(_workspaces.Update);
    }

    [Theory]
    [InlineData("""{"diskSpace":5}""")]
    [InlineData("""{"storageQuota":-5}""")]
    [InlineData("""{"storageQuota":"1"}""")]
    [InlineData("[]")]
    public async Task UnknownKeyOrBadValue_IsValidationOnLimitsOverrides_NoStoreCall(string json)
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send(limits: json));

        Assert.Equal("limitsOverrides", ex.Field);
        Assert.Null(_workspaces.Update);
    }

    [Fact]
    public async Task EmptyObject_ClearsOverrides()
    {
        await Send(limits: "{}");

        Assert.NotNull(_workspaces.Update!.LimitsOverrides);
        Assert.Equal(0, _workspaces.Update.LimitsOverrides.Count);
    }

    [Fact]
    public async Task Valid_PassesNormalizedNameTrimmedPlanParsedOverridesAndHashedIp()
    {
        await Send("  Brand\r\nTeam ", " free ", """{"storageQuota":1024}""", "203.0.113.7");

        var update = _workspaces.Update!;
        Assert.Equal((_orgId, _wsId, _userId), (update.OrgId, update.WorkspaceId, update.ActorId));
        Assert.Equal("Brand Team", update.Name);
        Assert.Equal("free", update.PlanCode);
        Assert.Equal(1024, update.LimitsOverrides!.StorageQuota);
        Assert.Equal(_telemetry.IpSlot("203.0.113.7"), update.IpHash);
    }

    [Fact]
    public async Task AbsentFields_PassNull()
    {
        await Send();

        var update = _workspaces.Update!;
        Assert.Null(update.Name);
        Assert.Null(update.PlanCode);
        Assert.Null(update.LimitsOverrides);
        Assert.Null(update.IpHash);
    }

    [Fact]
    public async Task BlankName_IsValidationOnName()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send(name: "   "));
        Assert.Equal("name", ex.Field);
    }

    [Fact]
    public async Task TooLongName_IsValidationOnName()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send(name: new string('a', Workspace.NameMaxLength + 1)));
        Assert.Equal("name", ex.Field);
    }

    [Fact]
    public async Task BlankPlan_IsValidationOnPlan()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send(plan: "  "));
        Assert.Equal("plan", ex.Field);
        Assert.Null(_workspaces.Update);
    }

    [Fact]
    public async Task NotFound_IsNotFound()
    {
        _workspaces.Result = new WorkspaceUpdateResult(WorkspaceUpdateOutcome.NotFound);

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Send(name: "x"));
    }

    [Fact]
    public async Task GeneralRename_IsValidationOnName()
    {
        _workspaces.Result = new WorkspaceUpdateResult(WorkspaceUpdateOutcome.GeneralRename);

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send(name: "HQ"));
        Assert.Equal("name", ex.Field);
    }

    [Fact]
    public async Task NameTaken_CarriesExistingName()
    {
        _workspaces.Result = new WorkspaceUpdateResult(WorkspaceUpdateOutcome.NameTaken, ExistingName: "Marketing");

        var ex = await Assert.ThrowsAsync<WorkspaceNameTakenException>(() => Send(name: "marketing"));
        Assert.Equal("Marketing", ex.ExistingName);
    }

    [Fact]
    public async Task PlanNotFound_IsValidationOnPlan()
    {
        _workspaces.Result = new WorkspaceUpdateResult(WorkspaceUpdateOutcome.PlanNotFound);

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send(plan: "nope"));
        Assert.Equal("plan", ex.Field);
    }

    [Theory]
    [InlineData(WorkspaceUpdateOutcome.Updated)]
    [InlineData(WorkspaceUpdateOutcome.Unchanged)]
    public async Task UpdatedOrUnchanged_ReturnsStoreResult(WorkspaceUpdateOutcome outcome)
    {
        _workspaces.Result = new WorkspaceUpdateResult(outcome, "Ops", "free");

        var result = await Send(name: "Ops");

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal("Ops", result.Name);
    }

    private sealed class StubWorkspaceStore : IWorkspaceStore
    {
        public WorkspaceUpdateResult Result { get; set; } = new(WorkspaceUpdateOutcome.Updated, "x", "free");
        public WorkspaceUpdate? Update { get; private set; }

        public Task<WorkspaceUpdateResult> UpdateAsync(WorkspaceUpdate update, CancellationToken ct)
        {
            Update = update;
            return Task.FromResult(Result);
        }

        public Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, WorkspaceSentTotals>> SumSentByWorkspaceAsync(Guid orgId, DateTime sinceUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
    }
}
