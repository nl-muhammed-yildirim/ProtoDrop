using System.Text.Json;
using wa.application.UseCases.Scim;
using wa.application.unit.Sso;
using wa.domain;

namespace wa.application.unit.Scim;

// US-039-02: the group handlers emit scim.group_synced on create, delete and a member-set change only (G6); a rename alone and an identical re-push emit nothing.
public class ScimGroupHandlerTests
{
    private static readonly Guid Org = Guid.NewGuid();
    private static readonly Guid U1 = Guid.NewGuid();
    private static readonly Guid U2 = Guid.NewGuid();
    private readonly FakeScimGroupStore _store = new();
    private readonly SsoMemberSignInHandlerTests.RecordingEvents _events = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));

    private Task<ScimGroupResource> Create(string name = "Engineering", params Guid[] members) =>
        new ScimUpsertGroupHandler(_store, _events, _time).Handle(new ScimUpsertGroupCommand(Org, "acme", null, new ScimGroupWrite(name, null, members), null), CancellationToken.None);

    private Task<ScimGroupResource> Patch(Guid id, params ScimPatchOperation[] ops) =>
        new ScimUpsertGroupHandler(_store, _events, _time).Handle(new ScimUpsertGroupCommand(Org, "acme", id, null, ops), CancellationToken.None);

    private static ScimPatchOperation Op(string op, string path, string json) => new(op, path, JsonDocument.Parse(json).RootElement.Clone());

    private static string Members(params Guid[] ids) => "[" + string.Join(",", ids.Select(i => $"{{\"value\":\"{i}\"}}")) + "]";

    private static object Prop(EventEnvelope e, string name) => e.Payload!.GetType().GetProperty(name)!.GetValue(e.Payload)!;

    [Fact]
    public async Task Create_EmitsOnce_WithOrgAndGroupId_AndNothingElse()
    {
        var r = await Create("Engineering", U1);

        var e = Assert.Single(_events.Published);
        Assert.Equal(EventType.ScimGroupSynced, e.Type);
        Assert.Equal(Org.ToString("n"), e.PartitionKey);
        Assert.Equal(Org, Prop(e, "orgId"));
        Assert.Equal(r.Id, Prop(e, "groupId"));
        Assert.Equal(2, e.Payload!.GetType().GetProperties().Length);
    }

    [Fact]
    public async Task Create_ZeroMembers_StillEmits()
    {
        await Create("Empty");

        Assert.Single(_events.Published);
    }

    [Fact]
    public async Task Create_DuplicateNameInOtherCase_IsConflict_NoEvent()
    {
        await Create("Engineering");
        _events.Published.Clear();

        var ex = await Assert.ThrowsAsync<ScimRequestException>(() => Create("ENGINEERING"));

        Assert.Equal(409, ex.Status);
        Assert.Equal("uniqueness", ex.ScimType);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Create_BlankName_IsInvalidValue_NoEvent()
    {
        var ex = await Assert.ThrowsAsync<ScimRequestException>(() => Create(" "));

        Assert.Equal("invalidValue", ex.ScimType);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Patch_UnchangedMemberSet_EmitsNothing_AndWritesNoAudit()
    {
        var r = await Create("Engineering", U1);
        _events.Published.Clear();
        var audit = _store.AuditRows;

        await Patch(r.Id, Op("add", "members", Members(U1)));

        Assert.Empty(_events.Published);
        Assert.Equal(audit, _store.AuditRows);
    }

    [Fact]
    public async Task Patch_RenameOnly_WritesAudit_ButEmitsNothing()
    {
        var r = await Create("Engineering", U1);
        _events.Published.Clear();
        var audit = _store.AuditRows;

        var renamed = await Patch(r.Id, Op("replace", "displayName", "\"Platform\""));

        Assert.Equal("Platform", renamed.DisplayName);
        Assert.Empty(_events.Published);
        Assert.Equal(audit + 1, _store.AuditRows);
    }

    [Fact]
    public async Task Patch_MemberChange_EmitsOnce_EvenWithSeveralOps()
    {
        var r = await Create("Engineering", U1);
        _events.Published.Clear();

        var after = await Patch(r.Id, Op("add", "members", Members(U2)), Op("remove", "members", Members(U1)));

        Assert.Equal([U2], after.Members);
        Assert.Single(_events.Published);
    }

    [Fact]
    public async Task Patch_UnknownGroup_IsNotFound()
    {
        var ex = await Assert.ThrowsAsync<ScimRequestException>(() => Patch(Guid.NewGuid(), Op("add", "members", Members(U1))));

        Assert.Equal(404, ex.Status);
    }

    [Fact]
    public async Task Patch_UnknownMember_IsInvalidValue_NoEvent()
    {
        _store.KnownUsers = [U1];
        var r = await Create("Engineering", U1);
        _events.Published.Clear();

        var ex = await Assert.ThrowsAsync<ScimRequestException>(() => Patch(r.Id, Op("add", "members", Members(U2))));

        Assert.Equal("invalidValue", ex.ScimType);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Delete_EmitsOnce_ThenNotFound()
    {
        var r = await Create("Engineering", U1);
        _events.Published.Clear();
        var handler = new ScimDeleteGroupHandler(_store, _events, _time);

        await handler.Handle(new ScimDeleteGroupCommand(Org, "acme", r.Id), CancellationToken.None);

        var e = Assert.Single(_events.Published);
        Assert.Equal(r.Id, Prop(e, "groupId"));
        var ex = await Assert.ThrowsAsync<ScimRequestException>(() => handler.Handle(new ScimDeleteGroupCommand(Org, "acme", r.Id), CancellationToken.None));
        Assert.Equal(404, ex.Status);
        Assert.Single(_events.Published);
    }

    [Fact]
    public async Task Get_ExcludedMembers_OmitsThem_AndUnknownIsNotFound()
    {
        var r = await Create("Engineering", U1);
        var handler = new ScimGetGroupHandler(_store);

        var without = await handler.Handle(new ScimGetGroupQuery(Org, r.Id, false), CancellationToken.None);
        var with = await handler.Handle(new ScimGetGroupQuery(Org, r.Id, true), CancellationToken.None);

        Assert.Null(without.Members);
        Assert.Equal([U1], with.Members);
        await Assert.ThrowsAsync<ScimRequestException>(() => handler.Handle(new ScimGetGroupQuery(Org, Guid.NewGuid(), true), CancellationToken.None));
    }

    [Fact]
    public async Task List_FilterNoMatch_IsEmptyNotError_AndCountIsClamped()
    {
        await Create("Engineering");
        var handler = new ScimListGroupsHandler(_store);

        var none = await handler.Handle(new ScimListGroupsQuery(Org, new ScimGroupFilter(false, "nope"), 0, 10, true), CancellationToken.None);
        var byName = await handler.Handle(new ScimListGroupsQuery(Org, new ScimGroupFilter(false, "engineering"), 1, 100000, true), CancellationToken.None);

        Assert.Equal(0, none.TotalResults);
        Assert.Empty(none.Resources);
        Assert.Equal(1, byName.TotalResults);
    }
}
