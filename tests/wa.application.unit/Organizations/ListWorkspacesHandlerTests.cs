using wa.application.Limits;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-043-01: list workspaces handler.</summary>
public class ListWorkspacesHandlerTests
{
    private static readonly DateTime Created = new(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
    private readonly StubMemberStore _members = new();
    private readonly StubWorkspaceStore _workspaces = new();
    private readonly StubUsageByWorkspace _usage = new();
    private readonly StubWorkspacePlan _plans = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));

    private Task<IReadOnlyList<WorkspaceSummary>> Send() =>
        new ListWorkspacesHandler(_members, _workspaces, _usage, _plans, _time).Handle(new ListWorkspacesQuery(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

    private static WorkspaceRow Row(string name, byte status = Workspace.ActiveStatus, string? overrides = null) =>
        new(Guid.NewGuid(), name, null, "business", status, Created, overrides);

    [Fact]
    public async Task GeneralFirst_MemberCountsAndUsagePerWorkspace()
    {
        var alpha = Row("Alpha");
        var general = Row(Workspace.GeneralName);
        var zulu = Row("Zulu", status: 1);
        _workspaces.Rows.AddRange([alpha, general, zulu]);
        _workspaces.MemberCounts[general.Id] = 3;
        _workspaces.MemberCounts[alpha.Id] = 2;
        _usage.Bytes[alpha.Id] = 500;
        _usage.Counts[alpha.Id] = 2;

        var items = await Send();

        Assert.Equal(["General", "Alpha", "Zulu"], items.Select(i => i.Name));
        Assert.Equal([3, 2, 0], items.Select(i => i.MemberCount));
        Assert.Equal([0L, 500L, 0L], items.Select(i => i.StorageBytes));
        Assert.Equal([0, 2, 0], items.Select(i => i.ActiveTransfers));
        Assert.Equal(1, items[2].Status);
    }

    [Fact]
    public async Task Meters_AllowedFromWorkspacePlan_PerRow()
    {
        var alpha = Row("Alpha");
        var beta = Row("Beta");
        _workspaces.Rows.AddRange([alpha, beta]);
        _plans.Limits[alpha.Id] = new LimitsRecord { StorageQuota = 5000, ActiveTransfersMax = 10 };
        _plans.Limits[beta.Id] = new LimitsRecord { StorageQuota = 900, ActiveTransfersMax = -1 };

        var items = await Send();

        Assert.Equal([5000L, 900L], items.Select(i => i.StorageAllowedBytes));
        Assert.Equal([10, (int?)null], items.Select(i => i.ActiveTransfersAllowed));
    }

    [Fact]
    public async Task Meters_Sent30d_PerWorkspace_ZeroWhenAbsent()
    {
        var alpha = Row("Alpha");
        var beta = Row("Beta");
        _workspaces.Rows.AddRange([alpha, beta]);
        _workspaces.Sent[alpha.Id] = new WorkspaceSentTotals(1234, 3);

        var items = await Send();

        Assert.Equal([1234L, 0L], items.Select(i => i.SentBytes30d));
        Assert.Equal([3, 0], items.Select(i => i.SentCount30d));
        Assert.Equal(_time.GetUtcNow().UtcDateTime.AddDays(-30), _workspaces.SinceUtc);
    }

    [Fact]
    public async Task Overrides_PresentKeysInKeyOrder_EmptyWhenNone()
    {
        var alpha = Row("Alpha", overrides: "{\"storageQuota\":0,\"retentionDays\":3}");
        var beta = Row("Beta");
        _workspaces.Rows.AddRange([alpha, beta]);

        var items = await Send();

        Assert.Equal(["retentionDays", "storageQuota"], items[0].LimitsOverrides!.Keys);
        Assert.Equal([3L, 0L], items[0].LimitsOverrides!.Values);
        Assert.NotNull(items[1].LimitsOverrides);
        Assert.Empty(items[1].LimitsOverrides!);
    }

    [Theory]
    [InlineData("{\"diskSpace\":1}", Workspace.ActiveStatus)]
    [InlineData("{\"storageQuota\":\"1\"}", Workspace.ActiveStatus)]
    [InlineData("[1]", Workspace.ActiveStatus)]
    [InlineData("{not json", Workspace.ActiveStatus)]
    [InlineData("{\"diskSpace\":1}", (byte)1)]
    [InlineData("{not json", (byte)1)]
    public async Task InvalidStoredOverrides_FailsClosed(string json, byte status)
    {
        var row = Row("Alpha", status, json);
        _workspaces.Rows.Add(row);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(Send);

        Assert.Contains(row.Id.ToString("N"), ex.Message);
        Assert.DoesNotContain("diskSpace\":1", ex.Message);
    }

    [Fact]
    public async Task Member_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(Send);
    }

    [Fact]
    public async Task NonMember_IsNotFound()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(Send);
    }

    private sealed class StubWorkspaceStore : IWorkspaceStore
    {
        public List<WorkspaceRow> Rows { get; } = [];
        public Dictionary<Guid, int> MemberCounts { get; } = [];
        public Dictionary<Guid, WorkspaceSentTotals> Sent { get; } = [];
        public DateTime? SinceUtc { get; private set; }

        public Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct) => Task.FromResult<IReadOnlyList<WorkspaceRow>>(Rows);
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<Guid, int>>(MemberCounts);
        public Task<IReadOnlyDictionary<Guid, WorkspaceSentTotals>> SumSentByWorkspaceAsync(Guid orgId, DateTime sinceUtc, CancellationToken ct)
        {
            SinceUtc = sinceUtc;
            return Task.FromResult<IReadOnlyDictionary<Guid, WorkspaceSentTotals>>(Sent);
        }

        public Task<WorkspaceUpdateResult> UpdateAsync(WorkspaceUpdate update, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubWorkspacePlan : IPlanContextAccessor
    {
        public Dictionary<Guid, LimitsRecord> Limits { get; } = [];

        public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PlanContext> GetForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanContext("business", Limits.GetValueOrDefault(workspaceId!.Value) ?? new LimitsRecord { StorageQuota = 1000, ActiveTransfersMax = -1 }, new PlanFeatures()));
    }

    private sealed class StubUsageByWorkspace : ITransferStore
    {
        public Dictionary<Guid, long> Bytes { get; } = [];
        public Dictionary<Guid, int> Counts { get; } = [];

        public Task<long> GetWorkspaceActiveStorageBytesAsync(Guid workspaceId, CancellationToken ct) => Task.FromResult(Bytes.GetValueOrDefault(workspaceId));
        public Task<int> GetWorkspaceActiveTransferCountAsync(Guid workspaceId, CancellationToken ct) => Task.FromResult(Counts.GetValueOrDefault(workspaceId));

        public Task<long> GetActiveStorageBytesAsync(Guid ownerId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> TransferExistsByLinkIdAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveFinalizeAsync(Transfer transfer, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, IdempotencyKey idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> GetActiveTransferCountAsync(Guid ownerId, CancellationToken ct) => throw new NotSupportedException();
        public Task<(List<MyTransferRow> Items, string? NextCursor)> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, IReadOnlyCollection<byte>? statuses, CancellationToken ct) => throw new NotSupportedException();
        public Task<GetMyTransferResult?> GetByOwnerAsync(Guid ownerId, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<MarkDeleteResult?> MarkDeletedAsync(Guid id, Guid ownerId, DateTime deletedAtUtc, CancellationToken ct) => throw new NotSupportedException();
    }
}
