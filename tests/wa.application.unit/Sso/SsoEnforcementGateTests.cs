using System.Text;
using wa.application.UseCases.Sso;
using wa.domain;

namespace wa.application.unit.Sso;

/// <summary>Hand-written lookup stub shared by the gate and the auth handler tests (no Moq).</summary>
public sealed class StubEnforcementLookup : ISsoEnforcementLookup
{
    /// <summary>Gets or sets the answer; null means the user is not enforced.</summary>
    public SsoEnforcement? Result { get; set; }

    /// <inheritdoc />
    public Task<SsoEnforcement?> FindAsync(Guid userId, CancellationToken ct) => Task.FromResult(Result);
}

/// <summary>US-038-04 (FR-038-5, AC-038-3): the local sign-in gate.</summary>
public class SsoEnforcementGateTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("test-key-test-key-test-key-test-key-0123");
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));
    private readonly StubEnforcementLookup _lookup = new();
    private readonly SsoLinkCookie _cookie;
    private readonly SsoEnforcementGate _gate;
    private readonly Guid _orgId = Guid.NewGuid();

    public SsoEnforcementGateTests()
    {
        _cookie = new SsoLinkCookie(Key, _time);
        _gate = new SsoEnforcementGate(_lookup, _cookie);
        _lookup.Result = new SsoEnforcement(_orgId, "acme", OrgMemberRole.Member);
    }

    private static AppUser User(bool confirmed = true, string? ext = null) =>
        new() { Id = Guid.NewGuid(), Email = "m@example.com", EmailConfirmed = confirmed, ExternalId = ext };

    private string Cookie(Guid uid, Guid orgId) =>
        _cookie.Issue(new SsoLinkPayload(1, uid, orgId, "acme", orgId.ToString("n") + ":sub", _time.GetUtcNow().Add(SsoLinkCookie.Lifetime).ToUnixTimeSeconds()));

    [Fact]
    public async Task NotEnforced_IsAllowed()
    {
        _lookup.Result = null;
        await _gate.EnsureLocalSignInAllowedAsync(User(), null, false, CancellationToken.None);
    }

    [Fact]
    public async Task Enforced_Member_ThrowsWithSlug()
    {
        var ex = await Assert.ThrowsAsync<SsoEnforcedException>(() => _gate.EnsureLocalSignInAllowedAsync(User(), null, false, CancellationToken.None));
        Assert.Equal("acme", ex.OrgSlug);
    }

    [Fact]
    public async Task Enforced_OrgAdmin_IsAllowed()
    {
        _lookup.Result = new SsoEnforcement(_orgId, "acme", OrgMemberRole.OrgAdmin);
        await _gate.EnsureLocalSignInAllowedAsync(User(), null, false, CancellationToken.None);
    }

    [Fact]
    public async Task ValidLinkCookie_SameUserAndOrg_NoExternalId_Confirmed_IsAllowed()
    {
        var u = User();
        await _gate.EnsureLocalSignInAllowedAsync(u, Cookie(u.Id, _orgId), false, CancellationToken.None);
    }

    [Fact]
    public async Task ValidLinkCookie_UnconfirmedButEmailProven_IsAllowed()
    {
        var u = User(confirmed: false);
        await _gate.EnsureLocalSignInAllowedAsync(u, Cookie(u.Id, _orgId), true, CancellationToken.None);
    }

    [Fact]
    public async Task ValidLinkCookie_UnconfirmedAndNotProven_Throws()
    {
        var u = User(confirmed: false);
        await Assert.ThrowsAsync<SsoEnforcedException>(() => _gate.EnsureLocalSignInAllowedAsync(u, Cookie(u.Id, _orgId), false, CancellationToken.None));
    }

    [Fact]
    public async Task LinkCookie_ForAnotherUser_Throws()
    {
        var u = User();
        await Assert.ThrowsAsync<SsoEnforcedException>(() => _gate.EnsureLocalSignInAllowedAsync(u, Cookie(Guid.NewGuid(), _orgId), false, CancellationToken.None));
    }

    [Fact]
    public async Task LinkCookie_ForAnotherOrg_Throws()
    {
        var u = User();
        await Assert.ThrowsAsync<SsoEnforcedException>(() => _gate.EnsureLocalSignInAllowedAsync(u, Cookie(u.Id, Guid.NewGuid()), false, CancellationToken.None));
    }

    [Fact]
    public async Task LinkCookie_Tampered_Throws()
    {
        var u = User();
        var value = Cookie(u.Id, _orgId);
        var tampered = value[..^2] + (value[^2] == 'A' ? 'B' : 'A') + value[^1];
        await Assert.ThrowsAsync<SsoEnforcedException>(() => _gate.EnsureLocalSignInAllowedAsync(u, tampered, false, CancellationToken.None));
    }

    [Fact]
    public async Task LinkCookie_UserAlreadyHasExternalId_Throws()
    {
        var u = User(ext: _orgId.ToString("n") + ":other");
        await Assert.ThrowsAsync<SsoEnforcedException>(() => _gate.EnsureLocalSignInAllowedAsync(u, Cookie(u.Id, _orgId), false, CancellationToken.None));
    }
}
