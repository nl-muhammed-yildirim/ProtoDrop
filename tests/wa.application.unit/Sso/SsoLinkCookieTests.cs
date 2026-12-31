using System.Text;
using wa.application.UseCases.Sso;

namespace wa.application.unit.Sso;

/// <summary>US-038-02 (D6): the signed link cookie round trips, rejects tampering and expires after 10 minutes.</summary>
public class SsoLinkCookieTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("test-key-test-key-test-key-test-key-0123");
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));

    private SsoLinkPayload Payload() =>
        new(1, Guid.NewGuid(), Guid.NewGuid(), "acme", "aaaa:subject-1", _time.GetUtcNow().Add(SsoLinkCookie.Lifetime).ToUnixTimeSeconds());

    [Fact]
    public void RoundTrip_ReturnsThePayload()
    {
        var cookie = new SsoLinkCookie(Key, _time);
        var payload = Payload();

        Assert.True(cookie.TryRead(cookie.Issue(payload), out var read));
        Assert.Equal(payload, read);
    }

    [Fact]
    public void TamperedPayload_IsRejected()
    {
        var cookie = new SsoLinkCookie(Key, _time);
        var other = cookie.Issue(Payload());
        var value = cookie.Issue(Payload());
        var tampered = other[..other.IndexOf('.', StringComparison.Ordinal)] + value[value.IndexOf('.', StringComparison.Ordinal)..];

        Assert.False(cookie.TryRead(tampered, out _));
    }

    [Fact]
    public void TamperedSignature_IsRejected()
    {
        var cookie = new SsoLinkCookie(Key, _time);
        var value = cookie.Issue(Payload());
        var tampered = value[..^2] + (value[^2] == 'A' ? 'B' : 'A') + value[^1];

        Assert.False(cookie.TryRead(tampered, out _));
    }

    [Fact]
    public void Expired_IsRejected()
    {
        var cookie = new SsoLinkCookie(Key, _time);
        var value = cookie.Issue(Payload());

        _time.Advance(SsoLinkCookie.Lifetime + TimeSpan.FromSeconds(1));

        Assert.False(cookie.TryRead(value, out _));
    }

    [Fact]
    public void WrongKey_IsRejected()
    {
        var value = new SsoLinkCookie(Key, _time).Issue(Payload());

        Assert.False(new SsoLinkCookie(Encoding.UTF8.GetBytes("another-key-another-key-another-key-0123"), _time).TryRead(value, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nodot")]
    [InlineData(".sig")]
    [InlineData("body.")]
    [InlineData("!!!.???")]
    public void Garbage_IsRejected(string? value) => Assert.False(new SsoLinkCookie(Key, _time).TryRead(value, out _));

    [Fact]
    public void StateCookieMac_DoesNotVerifyAsLinkCookie_AndTheReverse()
    {
        var state = new SsoStateCookie(Key, _time).Issue(new SsoStatePayload(1, "acme", Guid.NewGuid(), Guid.NewGuid(), "member", "s", "n", "v", _time.GetUtcNow().Add(SsoStateCookie.Lifetime).ToUnixTimeSeconds()));
        var link = new SsoLinkCookie(Key, _time).Issue(Payload());

        Assert.False(new SsoLinkCookie(Key, _time).TryRead(state, out _));
        Assert.False(new SsoStateCookie(Key, _time).TryRead(link, out _));
    }

    [Fact]
    public void CookieConstants_MatchTheDesign()
    {
        Assert.Equal("wa.sso.link", SsoLinkCookie.CookieName);
        Assert.Equal("/api/v1/auth/", SsoLinkCookie.CookiePath);
        Assert.Equal(TimeSpan.FromMinutes(10), SsoLinkCookie.Lifetime);
    }
}
