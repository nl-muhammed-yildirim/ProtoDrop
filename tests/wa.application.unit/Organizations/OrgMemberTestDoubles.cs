using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02: shared hand-rolled stubs for the organization member handler tests.</summary>
internal sealed class StubMemberStore : IOrgMemberStore
{
    public byte? CallerRole { get; set; } = OrgMemberRole.OrgAdmin;
    public List<string> AlreadyMembers { get; } = [];
    public OrgInviteBatch? Batch { get; private set; }
    public OrgAcceptOutcome AcceptOutcome { get; set; } = OrgAcceptOutcome.Joined;
    public Guid AcceptOrgId { get; set; } = Guid.NewGuid();
    public Guid? AcceptScimDeactivatedId { get; set; }
    public string? AcceptHash { get; private set; }
    public OrgMemberOutcome UpdateOutcome { get; set; } = OrgMemberOutcome.Done;
    public byte? UpdatedRole { get; private set; }
    public OrgMemberOutcome RemoveOutcome { get; set; } = OrgMemberOutcome.Done;
    public int ReHomed { get; set; }
    public string? LastIpHash { get; private set; }
    public List<OrgMemberListItem> ListRows { get; } = [];
    public (Guid OrgId, DateTime NowUtc)? ListedWith { get; private set; }

    public Task<byte?> GetCallerRoleAsync(Guid orgId, Guid userId, CancellationToken ct) => Task.FromResult(CallerRole);

    public Task<IReadOnlyList<OrgMemberListItem>> ListAsync(Guid orgId, DateTime nowUtc, CancellationToken ct)
    {
        ListedWith = (orgId, nowUtc);
        return Task.FromResult<IReadOnlyList<OrgMemberListItem>>(ListRows.ToList());
    }

    public Task<OrgInviteBatchResult> InviteAsync(OrgInviteBatch batch, CancellationToken ct)
    {
        Batch = batch;
        LastIpHash = batch.IpHash;
        return Task.FromResult(new OrgInviteBatchResult(
            batch.Invites.Where(i => !AlreadyMembers.Contains(i.Email)).ToList(),
            AlreadyMembers.ToList()));
    }

    public Task<OrgAcceptResult> AcceptAsync(Guid userId, string tokenHash, DateTime nowUtc, CancellationToken ct)
    {
        AcceptHash = tokenHash;
        return Task.FromResult(new OrgAcceptResult(AcceptOutcome, AcceptOrgId, AcceptScimDeactivatedId));
    }

    public Task<OrgMemberOutcome> UpdateRoleAsync(Guid orgId, Guid actorId, Guid targetId, byte role, string? ipHash, CancellationToken ct)
    {
        UpdatedRole = role;
        LastIpHash = ipHash;
        return Task.FromResult(UpdateOutcome);
    }

    public Task<OrgRemoveResult> RemoveAsync(Guid orgId, Guid actorId, Guid targetId, string? ipHash, DateTime nowUtc, CancellationToken ct)
    {
        LastIpHash = ipHash;
        return Task.FromResult(new OrgRemoveResult(RemoveOutcome, ReHomed, 0));
    }
}

internal sealed class StubUsers(AppUser? caller) : IAppUserStore
{
    public Task<AppUser?> GetByIdAsync(Guid userId, CancellationToken ct) => Task.FromResult(caller);
    public Task<AppUser?> FindByEmailAsync(string lowercasedEmail, CancellationToken ct) => throw new NotSupportedException();
    public Task CreateAsync(AppUser user, CancellationToken ct) => throw new NotSupportedException();
    public Task UpdateProfileAsync(Guid userId, string? displayName, string? theme, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> SoftDeleteWithReHomeAsync(Guid userId, DateTime deletedAtUtc, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ConfirmEmailAndClearPasswordAsync(Guid userId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
    public Task<DateTime?> GetSessionsValidAfterUtcAsync(Guid userId, CancellationToken ct) => throw new NotSupportedException();
}

internal sealed class StubPlanForOrg(int maxEmails) : IPlanContextAccessor
{
    public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new PlanContext("business", new LimitsRecord { MaxEmails = maxEmails }, new PlanFeatures()));
}

internal sealed class CapturingPublisher : IEventPublisher
{
    public List<EventEnvelope> Published { get; } = [];

    public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
    {
        Published.Add(envelope);
        return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
    }
}
