using wa.application.UseCases.Organizations;
using wa.domain;
using Xunit;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02 (TA-4.2 #52): the member list use case.</summary>
public sealed class ListOrgMembersHandlerTests
{
    private static readonly Guid OrgId = Guid.NewGuid();
    private readonly StubMemberStore _store = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));

    private static OrgMemberListItem Row(string email, string status) =>
        new(status == OrgMemberListStatus.Invited ? null : Guid.NewGuid(), status == OrgMemberListStatus.Invited ? Guid.NewGuid() : null,
            null, email, null, status, null, null, null, null);

    private Task<IReadOnlyList<OrgMemberListItem>> Send() =>
        new ListOrgMembersHandler(_store, _clock).Handle(new ListOrgMembersQuery(OrgId, Guid.NewGuid()), CancellationToken.None);

    [Fact]
    public async Task Admin_GetsRows_ActiveThenInvitedThenLeft_ByEmail()
    {
        _store.ListRows.Add(Row("a@x", OrgMemberListStatus.Left));
        _store.ListRows.Add(Row("b@x", OrgMemberListStatus.Invited));
        _store.ListRows.Add(Row("z@x", OrgMemberListStatus.Active));
        _store.ListRows.Add(Row("c@x", OrgMemberListStatus.Active));

        var rows = await Send();

        Assert.Equal(["c@x", "z@x", "b@x", "a@x"], rows.Select(r => r.Email));
        Assert.Equal((OrgId, _clock.GetUtcNow().UtcDateTime), _store.ListedWith);
    }

    [Fact]
    public async Task Member_Throws_Forbidden_StoreNotRead()
    {
        _store.CallerRole = OrgMemberRole.Member;
        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Send());
        Assert.Null(_store.ListedWith);
    }

    [Fact]
    public async Task NotAMember_Throws_NotFound()
    {
        _store.CallerRole = null;
        await Assert.ThrowsAsync<OrgNotFoundException>(() => Send());
        Assert.Null(_store.ListedWith);
    }

    [Fact]
    public async Task NullRequest_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => new ListOrgMembersHandler(_store, _clock).Handle(null!, CancellationToken.None));
}
