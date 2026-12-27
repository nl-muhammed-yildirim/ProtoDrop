using wa.application.UseCases.Organizations;
using wa.domain;
using wa.domain.Transfers;

namespace wa.application.unit.Organizations;

/// <summary>US-040-03 (FR-040-6, FR-040-3): the audit query handler.</summary>
public class QueryOrgAuditHandlerTests
{
    private readonly StubMemberStore _members = new();
    private readonly StubAuditStore _audit = new();

    private Task<QueryOrgAuditResult> Run(int limit = 25, string? cursor = null, string? actor = null) =>
        new QueryOrgAuditHandler(_members, _audit)
            .Handle(new QueryOrgAuditQuery(Guid.NewGuid(), Guid.NewGuid(), actor, null, null, null, null, cursor, limit), CancellationToken.None);

    [Fact]
    public async Task NotAMember_IsNotFound_StoreUntouched()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Run());

        Assert.Equal(0, _audit.PageCalls);
    }

    [Fact]
    public async Task Member_IsForbidden_StoreUntouched()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run());

        Assert.Equal(0, _audit.PageCalls);
    }

    [Fact]
    public async Task AdminGate_RunsBeforeFilterParsing()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run(cursor: "garbage", actor: new string('a', 999)));
    }

    [Fact]
    public async Task AsksForLimitPlusOne()
    {
        await Run(limit: 10);

        Assert.Equal(11, _audit.LastTake);
    }

    [Fact]
    public async Task MoreThanLimit_TrimsAndSetsCursorOfLastItem()
    {
        _audit.Rows = Enumerable.Range(1, 30).Select(i => StubAuditStore.Row(100 - i, new DateTime(2026, 3, 4, 10, 0, 0, DateTimeKind.Utc).AddMinutes(-i))).ToList();

        var r = await Run(limit: 25);

        Assert.Equal(25, r.Items.Count);
        var (at, id) = OrgAuditCursor.Decode(r.NextCursor!);
        Assert.Equal(r.Items[^1].AtUtc, at);
        Assert.Equal(r.Items[^1].Id, id);
    }

    [Fact]
    public async Task ExactlyLimit_HasNoCursor()
    {
        _audit.Rows = Enumerable.Range(1, 25).Select(i => StubAuditStore.Row(i)).ToList();

        var r = await Run(limit: 25);

        Assert.Equal(25, r.Items.Count);
        Assert.Null(r.NextCursor);
    }

    [Fact]
    public async Task Cursor_IsDecodedIntoAfter()
    {
        var at = new DateTime(2026, 3, 4, 10, 0, 0, DateTimeKind.Utc);

        await Run(cursor: OrgAuditCursor.Encode(at, 77));

        Assert.Equal((at, 77L), _audit.LastAfter);
    }

    [Fact]
    public async Task NoCursor_AfterIsNull()
    {
        await Run();

        Assert.Null(_audit.LastAfter);
    }

    [Fact]
    public async Task MalformedCursor_Throws() =>
        await Assert.ThrowsAsync<CursorFormatException>(() => Run(cursor: "garbage!"));

    [Fact]
    public async Task Filter_IsPassedToTheStore()
    {
        await Run(actor: "SYSTEM");

        Assert.Equal("system", _audit.LastFilter!.ActorEmail);
    }
}
