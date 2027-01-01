using System.Text;
using Microsoft.Extensions.Configuration;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>T-039-03 (AC-039-3, EC-039-3): generate, rotate with a 24 h grace, revoke and the bearer check.</summary>
public class ScimSecretHandlerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly StubMemberStore _members = new();
    private readonly FakeScimSecretStore _store;
    private readonly RecordingLogger _log = new();
    private readonly ManualTimeProvider _clock = new(T0);
    private readonly WaTelemetryReporter _telemetry;
    private readonly RecordingScimRejections _rejections = new();
    private readonly IConfiguration _config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Wa:Url:Api"] = "https://api.test" }).Build();

    public ScimSecretHandlerTests()
    {
        _store = new FakeScimSecretStore(_orgId);
        _telemetry = new WaTelemetryReporter(_log, Encoding.UTF8.GetBytes("k"));
    }

    private Task<RotateScimSecretResult> Rotate() =>
        new RotateScimSecretHandler(_members, _store, _telemetry, _config, _clock).Handle(new RotateScimSecretCommand(_orgId, Guid.NewGuid(), "203.0.113.7"), CancellationToken.None);

    private Task Revoke(bool previousOnly = false) =>
        new RevokeScimSecretHandler(_members, _store, _telemetry, _clock).Handle(new RevokeScimSecretCommand(_orgId, Guid.NewGuid(), previousOnly, "203.0.113.7"), CancellationToken.None);

    private Task<Guid?> Auth(string? secret, string slug = "acme") =>
        new AuthenticateScimHandler(_store, _telemetry, _clock, _rejections).Handle(new AuthenticateScimCommand(slug, secret is null ? null : "Bearer " + secret), CancellationToken.None);

    private int FailureLines() => _log.Entries.Count(e => e.RenderedText.StartsWith("scim_sync_failed", StringComparison.Ordinal));

    [Fact]
    public async Task FirstRotate_Generates_AndSecretAuthenticates()
    {
        var r = await Rotate();

        Assert.Equal(ScimSecretChange.Generated, _store.LastChange);
        Assert.True(r.Status.Active);
        Assert.Null(r.Status.PreviousExpiresAtUtc);
        Assert.Equal("https://api.test/scim/acme", r.Status.BaseUrl);
        Assert.Equal(_orgId, await Auth(r.Secret));
        Assert.NotNull(_store.LastIpHash);
        Assert.NotEqual("203.0.113.7", _store.LastIpHash);
    }

    [Fact]
    public async Task Rotation_OldAndNewWork_Until24Hours_ThenOnlyNew()
    {
        var old = (await Rotate()).Secret;
        var fresh = (await Rotate()).Secret;
        Assert.Equal(ScimSecretChange.Rotated, _store.LastChange);

        _clock.Advance(TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59));
        Assert.Equal(_orgId, await Auth(old));
        Assert.Equal(_orgId, await Auth(fresh));

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(await Auth(old));
        Assert.Equal(_orgId, await Auth(fresh));
        Assert.Equal(1, FailureLines());
    }

    [Fact]
    public async Task Rotation_StatusShowsPreviousExpiry()
    {
        await Rotate();
        var r = await Rotate();

        Assert.Equal(T0.UtcDateTime.AddHours(24), r.Status.PreviousExpiresAtUtc);
    }

    [Fact]
    public async Task SecondRotationInsideGrace_DropsOldestAtOnce()
    {
        var first = (await Rotate()).Secret;
        var second = (await Rotate()).Secret;
        var third = (await Rotate()).Secret;

        Assert.Null(await Auth(first));
        Assert.Equal(_orgId, await Auth(second));
        Assert.Equal(_orgId, await Auth(third));
    }

    [Fact]
    public async Task RevokeAll_CurrentFails_WithOneTelemetryLine_AndStatusInactive()
    {
        var secret = (await Rotate()).Secret;
        await Revoke();

        Assert.Null(await Auth(secret));
        Assert.Equal(1, FailureLines());
        Assert.Contains(_log.Entries, e => e.RenderedText == "scim_sync_failed acme unauthorized");
        Assert.Equal(_orgId, Assert.Single(_rejections.OrgIds));
        Assert.False(ScimStatusFactory.From(await _store.GetAsync(_orgId, default), "u", T0.UtcDateTime).Active);
    }

    [Fact]
    public async Task RevokePrevious_OldFails_NewWorks()
    {
        var old = (await Rotate()).Secret;
        var fresh = (await Rotate()).Secret;
        await Revoke(previousOnly: true);

        Assert.Null(await Auth(old));
        Assert.Equal(_orgId, await Auth(fresh));
    }

    [Fact]
    public async Task Revoke_NothingToRevoke_IsNotFound()
    {
        await Assert.ThrowsAsync<OrgNotFoundException>(() => Revoke());
        await Rotate();
        await Assert.ThrowsAsync<OrgNotFoundException>(() => Revoke(previousOnly: true));
    }

    [Fact]
    public async Task UnknownSlug_Null_TelemetryUnknown()
    {
        var secret = (await Rotate()).Secret;

        Assert.Null(await Auth(secret, "nope"));
        Assert.Contains(_log.Entries, e => e.RenderedText == "scim_sync_failed unknown unauthorized");
        Assert.Empty(_rejections.OrgIds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("scim_short")]
    [InlineData("Basic abc")]
    public async Task MalformedOrMissingHeader_Null(string? header)
    {
        await Rotate();
        var r = await new AuthenticateScimHandler(_store, _telemetry, _clock, _rejections).Handle(new AuthenticateScimCommand("acme", header), CancellationToken.None);

        Assert.Null(r);
        Assert.Equal(1, FailureLines());
    }

    [Fact]
    public async Task NonAdmin_Forbidden_NonMember_NotFound()
    {
        _members.CallerRole = OrgMemberRole.Member;
        await Assert.ThrowsAsync<OrganizationForbiddenException>(Rotate);
        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Revoke());

        _members.CallerRole = null;
        await Assert.ThrowsAsync<OrgNotFoundException>(Rotate);
        await Assert.ThrowsAsync<OrgNotFoundException>(() => Revoke());
    }

    [Fact]
    public async Task NoSecretOrHeaderText_InLogOutput()
    {
        var secret = (await Rotate()).Secret;
        await Auth("scim_" + new string('a', 64));
        await Revoke();
        await Auth(secret);

        Assert.DoesNotContain(_log.Entries, e => e.RenderedText.Contains(secret, StringComparison.Ordinal) || e.RenderedText.Contains("Bearer", StringComparison.Ordinal));
        Assert.DoesNotContain(_log.Entries, e => e.Args.Any(a => a is string s && (s.Contains("scim_", StringComparison.Ordinal) || s.Contains("Bearer", StringComparison.Ordinal))));
    }

    [Fact]
    public void Status_Stale_OnlyWhenActive_AndSyncOlderThanSevenDays()
    {
        var now = T0.UtcDateTime;
        var state = new ScimSecretState(_orgId, "acme", new byte[32], null, null, now.AddDays(-8), now.AddDays(-1));

        Assert.True(ScimStatusFactory.From(state, "u", now).Stale);
        Assert.False(ScimStatusFactory.From(state with { LastSyncAtUtc = now.AddDays(-6) }, "u", now).Stale);
        Assert.False(ScimStatusFactory.From(state with { LastSyncAtUtc = null }, "u", now).Stale);
        Assert.False(ScimStatusFactory.From(state with { CurrentHash = null }, "u", now).Stale);
        Assert.False(ScimStatusFactory.From(null, "u", now).Active);
    }

    [Fact]
    public void Status_CarriesProvisionedUserCount()
    {
        var now = T0.UtcDateTime;
        var state = new ScimSecretState(_orgId, "acme", new byte[32], null, null, now, null, 7);

        Assert.Equal(7, ScimStatusFactory.From(state, "u", now).ProvisionedUsers);
        Assert.Equal(0, ScimStatusFactory.From(null, "u", now).ProvisionedUsers);
    }

    [Fact]
    public async Task ReportSyncAge_EmitsMetricPerActiveOrg()
    {
        await Rotate();
        _store.LastSync = T0.UtcDateTime.AddSeconds(-90);

        var n = await new ReportScimSyncAgeHandler(_store, _telemetry, _clock).RunAsync(CancellationToken.None);

        Assert.Equal(1, n);
        Assert.Contains(_log.Entries, e => e.RenderedText == "scim.last_sync_age_seconds acme 90");
    }
}
