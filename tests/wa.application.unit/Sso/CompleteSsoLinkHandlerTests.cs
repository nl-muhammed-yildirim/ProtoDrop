using System.Text;
using System.Text.Json;
using wa.application.Telemetry;
using wa.application.UseCases.Sso;
using wa.domain;
using wa.domain.Scim;

namespace wa.application.unit.Sso;

/// <summary>US-038-02 (D-44, D6, D7): the link step that follows a normal sign-in.</summary>
public class CompleteSsoLinkHandlerTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("test-key-test-key-test-key-test-key-0123");
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));
    private readonly SsoMemberSignInHandlerTests.FakeAccounts _accounts = new();
    private readonly SsoMemberSignInHandlerTests.RecordingEvents _events = new();
    private readonly CapturingLogger<WaTelemetryReporter> _logger = new();
    private readonly SsoLinkCookie _cookie;
    private readonly Guid _uid = Guid.NewGuid();
    private readonly Guid _orgId = Guid.NewGuid();

    public CompleteSsoLinkHandlerTests() => _cookie = new SsoLinkCookie(Key, _time);

    private string Cookie() => _cookie.Issue(new SsoLinkPayload(1, _uid, _orgId, "acme", "ext-1", _time.GetUtcNow().Add(SsoLinkCookie.Lifetime).ToUnixTimeSeconds()));

    private Task<string> Run(Guid userId, string? cookie) =>
        new CompleteSsoLinkHandler(_cookie, _accounts, _events, new WaTelemetryReporter(_logger, [1, 2, 3]), _time)
            .Handle(new CompleteSsoLinkCommand(userId, cookie), CancellationToken.None);

    [Fact]
    public async Task Linked_WritesTheLink_AndPublishesSsoLogin_Once()
    {
        Assert.Equal("linked", await Run(_uid, Cookie()));

        Assert.Equal((_uid, "ext-1"), _accounts.Linked);
        var e = Assert.Single(_events.Published);
        Assert.Equal(EventType.SsoLogin, e.Type);
        Assert.Equal(_orgId.ToString("n"), e.PartitionKey);
        Assert.Contains(_logger.Entries, x => x.Message == "sso_login acme");
    }

    [Fact]
    public async Task Linked_ScimDeactivatedOnJoin_PublishesScimUserSynced_AndSsoLogin()
    {
        _accounts.ScimDeactivatedId = Guid.NewGuid();

        Assert.Equal("linked", await Run(_uid, Cookie()));

        Assert.Equal([EventType.ScimUserSynced, EventType.SsoLogin], _events.Published.Select(e => e.Type));
        var synced = _events.Published.First();
        Assert.Equal(_orgId.ToString("n"), synced.PartitionKey);
        var payload = JsonSerializer.SerializeToElement(synced.Payload);
        Assert.Equal(_accounts.ScimDeactivatedId, payload.GetProperty("userId").GetGuid());
        Assert.Equal(ScimProtocol.ActionDeactivated, payload.GetProperty("action").GetString());
    }

    [Fact]
    public async Task OtherAccount_LinksNothing()
    {
        Assert.Equal("other_account", await Run(Guid.NewGuid(), Cookie()));

        Assert.Null(_accounts.Linked);
        Assert.Empty(_events.Published);
    }

    [Theory]
    [InlineData(SsoLinkOutcome.Conflict, "conflict")]
    [InlineData(SsoLinkOutcome.Unconfirmed, "unconfirmed")]
    [InlineData(SsoLinkOutcome.NotFound, "expired")]
    [InlineData(SsoLinkOutcome.AlreadyLinked, "linked")]
    public async Task StoreOutcome_IsMapped_WithoutEvent(SsoLinkOutcome outcome, string wire)
    {
        _accounts.LinkResult = outcome;

        Assert.Equal(wire, await Run(_uid, Cookie()));
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Tampered_Expired_OrMissingCookie_IsExpired()
    {
        var value = Cookie();

        Assert.Equal("expired", await Run(_uid, value[..^2] + "AA"));
        Assert.Equal("expired", await Run(_uid, null));
        _time.Advance(SsoLinkCookie.Lifetime + TimeSpan.FromSeconds(1));
        Assert.Equal("expired", await Run(_uid, value));
        Assert.Null(_accounts.Linked);
    }
}
