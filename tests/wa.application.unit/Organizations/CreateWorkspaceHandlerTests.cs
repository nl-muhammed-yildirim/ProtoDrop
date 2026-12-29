using System.Text;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-043-01: create workspace handler.</summary>
public class CreateWorkspaceHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
    private readonly StubMemberStore _members = new();
    private readonly StubWorkspaceStore _workspaces = new();
    private readonly WaTelemetryReporter _telemetry = new(new RecordingLogger(), Encoding.UTF8.GetBytes("k"));
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();

    private Task<WorkspaceSummary> Send(string? name, string? description = null, string? ip = null) =>
        new CreateWorkspaceHandler(_members, _workspaces, _telemetry, new ManualTimeProvider(Now))
            .Handle(new CreateWorkspaceCommand(_orgId, _userId, name, description, ip), CancellationToken.None);

    [Fact]
    public async Task Valid_TrimsNormalizesAndReturnsZeroCounters()
    {
        var result = await Send("  Marketing  ", "   ", "203.0.113.7");

        var draft = _workspaces.Draft!;
        Assert.Equal("Marketing", draft.Name);
        Assert.Null(draft.Description);
        Assert.Equal(_orgId, draft.OrgId);
        Assert.Equal(_userId, draft.ActorId);
        Assert.Equal(Now.UtcDateTime, draft.CreatedAtUtc);
        Assert.Equal(_telemetry.IpSlot("203.0.113.7"), draft.IpHash);
        Assert.DoesNotContain("203.0.113.7", draft.IpHash);
        Assert.Equal(new WorkspaceSummary(draft.Id, "Marketing", null, "business", Workspace.ActiveStatus, 0, 0, 0, Now.UtcDateTime), result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task BlankName_FailsOnName(string? name)
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send(name));

        Assert.Equal("name", ex.Field);
        Assert.Null(_workspaces.Draft);
    }

    [Fact]
    public async Task LengthLimits_MaxPasses_OneMoreFails()
    {
        await Send(new string('a', Workspace.NameMaxLength), new string('d', Workspace.DescriptionMaxLength));

        var name = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send(new string('a', Workspace.NameMaxLength + 1)));
        var description = await Assert.ThrowsAsync<OrganizationValidationException>(() => Send("ok", new string('d', Workspace.DescriptionMaxLength + 1)));

        Assert.Equal("name", name.Field);
        Assert.Equal("description", description.Field);
    }

    [Theory]
    [InlineData("General")]
    [InlineData("general")]
    [InlineData(" GENERAL ")]
    public async Task General_AnyCase_IsTaken_StoreNotCalled(string name)
    {
        var ex = await Assert.ThrowsAsync<WorkspaceNameTakenException>(() => Send(name));

        Assert.Equal("General", ex.ExistingName);
        Assert.Null(_workspaces.Draft);
    }

    [Fact]
    public async Task StoreClash_ThrowsWithStoredName()
    {
        _workspaces.Result = new WorkspaceCreateResult(null, "Marketing");

        var ex = await Assert.ThrowsAsync<WorkspaceNameTakenException>(() => Send("marketing"));

        Assert.Equal("Marketing", ex.ExistingName);
    }

    [Fact]
    public async Task Member_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Send("Marketing"));
        Assert.Null(_workspaces.Draft);
    }

    [Theory]
    [InlineData("Marketing")]
    [InlineData("")]
    public async Task NonMember_IsNotFound_BeforeValidation(string name)
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Send(name));
        Assert.Null(_workspaces.Draft);
    }

    private sealed class StubWorkspaceStore : IWorkspaceStore
    {
        public WorkspaceDraft? Draft { get; private set; }
        public WorkspaceCreateResult Result { get; set; } = new("business", null);

        public Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct)
        {
            Draft = draft;
            return Task.FromResult(Result);
        }

        public Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, WorkspaceSentTotals>> SumSentByWorkspaceAsync(Guid orgId, DateTime sinceUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceUpdateResult> UpdateAsync(WorkspaceUpdate update, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
    }
}
