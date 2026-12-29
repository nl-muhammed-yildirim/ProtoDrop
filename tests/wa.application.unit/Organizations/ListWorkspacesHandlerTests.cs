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

    private Task<IReadOnlyList<WorkspaceSummary>> Send() =>
        new ListWorkspacesHandler(_members, _workspaces, _usage).Handle(new ListWorkspacesQuery(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

    private static WorkspaceRow Row(string name, byte status = Workspace.ActiveStatus) => new(Guid.NewGuid(), name, null, "business", status, Created);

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

        public Task<WorkspaceCreateResult> CreateAsync(WorkspaceDraft draft, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<WorkspaceRow>> ListAsync(Guid orgId, CancellationToken ct) => Task.FromResult<IReadOnlyList<WorkspaceRow>>(Rows);
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveMembersByWorkspaceAsync(Guid orgId, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<Guid, int>>(MemberCounts);
        public Task<WorkspaceArchiveResult> ArchiveAsync(Guid orgId, Guid workspaceId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkspaceAssignResult> AssignMemberAsync(Guid orgId, Guid workspaceId, Guid targetUserId, Guid actorId, string? ipHash, CancellationToken ct) => throw new NotSupportedException();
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
