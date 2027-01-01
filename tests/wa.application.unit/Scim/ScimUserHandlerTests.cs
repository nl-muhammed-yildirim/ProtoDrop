using wa.application.UseCases.Scim;
using wa.application.unit.Sso;
using wa.domain;
using wa.domain.Scim;

namespace wa.application.unit.Scim;

// US-039-01: the SCIM handlers emit scim.user_synced only when something changed (D6) and map a missing resource to 404.
public class ScimUserHandlerTests
{
    private static readonly Guid Org = Guid.NewGuid();
    private readonly FakeScimUserStore _store = new();
    private readonly SsoMemberSignInHandlerTests.RecordingEvents _events = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));

    private static ScimUserWrite Write(string name = "ada@contoso.com", bool active = true) => new(name, null, "Ada", null, null, null, active);

    private Task<ScimUserResource> Create(ScimUserWrite w) => new ScimCreateUserHandler(_store, _events, _time).Handle(new ScimCreateUserCommand(Org, "acme", w), CancellationToken.None);

    private Task<ScimUserResource> Patch(Guid id, params ScimPatchOperation[] ops) =>
        new ScimUpdateUserHandler(_store, _events, _time).Handle(new ScimUpdateUserCommand(Org, "acme", id, null, ops), CancellationToken.None);

    private static string ActionOf(EventEnvelope e) => (string)e.Payload!.GetType().GetProperty("action")!.GetValue(e.Payload)!;

    private static ScimPatchOperation Active(bool v) =>
        new("replace", "active", System.Text.Json.JsonDocument.Parse(v ? "true" : "false").RootElement.Clone());

    [Fact]
    public async Task Create_EmitsCreated_WithOrgUserAndAction()
    {
        var r = await Create(Write());

        var e = Assert.Single(_events.Published);
        Assert.Equal(EventType.ScimUserSynced, e.Type);
        Assert.Equal("created", ActionOf(e));
        Assert.Equal(r.Id, e.Payload!.GetType().GetProperty("userId")!.GetValue(e.Payload));
        Assert.Equal(Org, e.Payload!.GetType().GetProperty("orgId")!.GetValue(e.Payload));
    }

    [Fact]
    public async Task Create_Duplicate_IsConflict_NoEvent()
    {
        await Create(Write());
        _events.Published.Clear();

        var ex = await Assert.ThrowsAsync<ScimRequestException>(() => Create(Write("ADA@contoso.com")));

        Assert.Equal(409, ex.Status);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Create_BlankUserName_IsInvalidValue() =>
        Assert.Equal("invalidValue", (await Assert.ThrowsAsync<ScimRequestException>(() => Create(Write(" ")))).ScimType);

    [Theory]
    [InlineData("jdoe")]
    [InlineData("Ada <ada@contoso.com>")]
    [InlineData("@contoso.com")]
    public async Task Create_UserNameNotAnEmail_IsInvalidValue_NoEvent(string name)
    {
        var ex = await Assert.ThrowsAsync<ScimRequestException>(() => Create(Write(name)));

        Assert.Equal("invalidValue", ex.ScimType);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Patch_UserNameToNonEmail_IsInvalidValue()
    {
        var r = await Create(Write());
        var op = new ScimPatchOperation("replace", "userName", System.Text.Json.JsonDocument.Parse("\"jdoe\"").RootElement.Clone());

        var ex = await Assert.ThrowsAsync<ScimRequestException>(() => Patch(r.Id, op));

        Assert.Equal("invalidValue", ex.ScimType);
    }

    [Fact]
    public async Task Patch_Deactivate_ThenReactivate_EmitTheRightActions()
    {
        var r = await Create(Write());
        _events.Published.Clear();

        await Patch(r.Id, Active(false));
        await Patch(r.Id, Active(true));

        Assert.Equal(["deactivated", "reactivated"], _events.Published.Select(ActionOf).ToArray());
    }

    [Fact]
    public async Task Patch_NoChange_EmitsNothing()
    {
        var r = await Create(Write());
        _events.Published.Clear();

        await Patch(r.Id, Active(true));

        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Put_SameData_EmitsNothing_ChangedName_EmitsUpdated()
    {
        var r = await Create(Write());
        _events.Published.Clear();
        var handler = new ScimUpdateUserHandler(_store, _events, _time);

        await handler.Handle(new ScimUpdateUserCommand(Org, "acme", r.Id, Write(), null), CancellationToken.None);
        Assert.Empty(_events.Published);
        await handler.Handle(new ScimUpdateUserCommand(Org, "acme", r.Id, Write() with { DisplayName = "A" }, null), CancellationToken.None);

        Assert.Equal("updated", ActionOf(Assert.Single(_events.Published)));
    }

    [Fact]
    public async Task Update_UnknownId_IsNotFound() =>
        Assert.Equal(404, (await Assert.ThrowsAsync<ScimRequestException>(() => Patch(Guid.NewGuid(), Active(false)))).Status);

    [Fact]
    public async Task Delete_EmitsDeleted_AndSecondDeleteIsNotFound()
    {
        var r = await Create(Write());
        _events.Published.Clear();
        var handler = new ScimDeleteUserHandler(_store, _events, _time);

        await handler.Handle(new ScimDeleteUserCommand(Org, "acme", r.Id), CancellationToken.None);

        Assert.Equal("deleted", ActionOf(Assert.Single(_events.Published)));
        Assert.Equal(404, (await Assert.ThrowsAsync<ScimRequestException>(() => handler.Handle(new ScimDeleteUserCommand(Org, "acme", r.Id), CancellationToken.None))).Status);
    }

    [Fact]
    public async Task List_ClampsCountAndStartIndex()
    {
        for (var i = 0; i < 3; i++) await Create(Write($"u{i}@contoso.com"));
        var handler = new ScimListUsersHandler(_store);

        var page = await handler.Handle(new ScimListUsersQuery(Org, null, -5, 1000), CancellationToken.None);

        Assert.Equal(1, page.StartIndex);
        Assert.Equal(3, page.TotalResults);
        Assert.Equal(3, page.Resources.Count);
    }

    [Fact]
    public async Task List_FilterByUserName_AndOtherOrgSeesNothing()
    {
        await Create(Write());
        var handler = new ScimListUsersHandler(_store);

        var hit = await handler.Handle(new ScimListUsersQuery(Org, new ScimUserFilter(false, "ada@contoso.com"), 1, 100), CancellationToken.None);
        var other = await handler.Handle(new ScimListUsersQuery(Guid.NewGuid(), null, 1, 100), CancellationToken.None);

        Assert.Single(hit.Resources);
        Assert.Empty(other.Resources);
    }
}
