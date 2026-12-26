using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02: AC-040-2 (invite by email), story EC self-invite, the admin gate and the MAX_EMAILS cap.</summary>
public class InviteOrgMemberHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Org = Guid.NewGuid();
    private static readonly Guid Caller = Guid.NewGuid();

    private readonly StubMemberStore _store = new();
    private readonly CapturingPublisher _events = new();
    private readonly RecordingLogger _log = new();
    private int _max = 25;

    private InviteOrgMemberHandler Build() => new(
        _store,
        new StubUsers(new AppUser { Id = Caller, Email = "Boss@Example.com" }),
        new StubPlanForOrg(_max),
        _events,
        new WaTelemetryReporter(_log, Encoding.UTF8.GetBytes("unit-test-key")),
        new ManualTimeProvider(Now));

    private Task<InviteOrgMemberResult> Run(string? emails, string? ip = null) =>
        Build().Handle(new InviteOrgMemberCommand(Org, Caller, emails, ip), CancellationToken.None);

    [Fact]
    public async Task Invites_PublishOneEnvelopePerAddress_WithRawTokenAndSevenDayExpiry() // AC-040-2, D-42
    {
        var result = await Run("a@example.com, B@example.com\nc@example.com;a@example.com", "203.0.113.7");

        Assert.Equal(3, result.Invites.Count);
        Assert.Equal(["a@example.com", "b@example.com", "c@example.com"], result.Invites.Select(i => i.Email));
        Assert.All(result.Invites, i => Assert.Equal(Now.UtcDateTime.AddDays(7), i.ExpiresAtUtc));
        Assert.Equal(3, _events.Published.Count);
        Assert.All(_events.Published, e => Assert.Equal(EventType.OrgMemberInvited, e.Type));

        var draft = _store.Batch!.Invites[0];
        var payload = JsonSerializer.SerializeToElement(_events.Published[0].Payload);
        var token = payload.GetProperty("token").GetString()!;
        Assert.Equal(draft.TokenId, payload.GetProperty("inviteId").GetGuid());
        Assert.Equal(Org, payload.GetProperty("orgId").GetGuid());
        Assert.NotEqual(draft.TokenHash, token); // the store gets the hash, only the event carries the raw token
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))), draft.TokenHash);
        Assert.NotNull(_store.Batch.IpHash);
        Assert.NotEqual("203.0.113.7", _store.Batch.IpHash);
    }

    [Fact]
    public async Task AlreadyMembers_AreReportedAndGetNoEvent()
    {
        _store.AlreadyMembers.Add("a@example.com");

        var result = await Run("a@example.com b@example.com");

        Assert.Equal(["a@example.com"], result.AlreadyMembers);
        Assert.Equal("b@example.com", Assert.Single(result.Invites).Email);
        Assert.Single(_events.Published);
    }

    [Fact]
    public async Task InvitingYourself_Throws_AndWritesNothing() // story EC: self-invite
    {
        await Assert.ThrowsAsync<OrgSelfInviteException>(() => Run("x@example.com, boss@example.com"));

        Assert.Null(_store.Batch);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task MoreThanMaxEmails_Throws_ExactlyMaxIsAllowed()
    {
        _max = 2;

        await Assert.ThrowsAsync<OrganizationValidationException>(() => Run("a@example.com b@example.com c@example.com"));
        var ok = await Run("a@example.com b@example.com");

        Assert.Equal(2, ok.Invites.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    [InlineData("a@example.com, nope")]
    public async Task BadAddresses_ThrowValidation(string? emails)
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(emails));

        Assert.Equal("emails", ex.Field);
    }

    [Fact]
    public async Task Member_IsForbidden()
    {
        _store.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run("a@example.com"));
    }

    [Fact]
    public async Task NonMember_GetsNotFound()
    {
        _store.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Run("a@example.com"));
    }
}
