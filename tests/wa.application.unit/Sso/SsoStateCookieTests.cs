using System.Text;
using wa.application.UseCases.Sso;

namespace wa.application.unit.Sso;

/// <summary>T-038-01 (D9, EC-038-6): the signed state cookie round trips, rejects tampering and expires after 10 minutes.</summary>
public class SsoStateCookieTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("test-key-test-key-test-key-test-key-0123");
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));

    private SsoStatePayload Payload() =>
        new(1, "acme", Guid.NewGuid(), Guid.NewGuid(), "test", "state", "nonce", "verifier", _time.GetUtcNow().Add(SsoStateCookie.Lifetime).ToUnixTimeSeconds());

    [Fact]
    public void RoundTrip_ReturnsThePayload()
    {
        var cookie = new SsoStateCookie(Key, _time);
        var payload = Payload();

        Assert.True(cookie.TryRead(cookie.Issue(payload), out var read));
        Assert.Equal(payload, read);
    }

    [Fact]
    public void TamperedPayload_IsRejected()
    {
        var cookie = new SsoStateCookie(Key, _time);
        var other = cookie.Issue(Payload());
        var value = cookie.Issue(Payload());
        var tampered = other[..other.IndexOf('.', StringComparison.Ordinal)] + value[value.IndexOf('.', StringComparison.Ordinal)..];

        Assert.False(cookie.TryRead(tampered, out _));
    }

    [Fact]
    public void TamperedSignature_IsRejected()
    {
        var cookie = new SsoStateCookie(Key, _time);
        var value = cookie.Issue(Payload());
        var tampered = value[..^2] + (value[^2] == 'A' ? 'B' : 'A') + value[^1];

        Assert.False(cookie.TryRead(tampered, out _));
    }

    [Fact]
    public void Expired_IsRejected()
    {
        var cookie = new SsoStateCookie(Key, _time);
        var value = cookie.Issue(Payload());

        _time.Advance(SsoStateCookie.Lifetime + TimeSpan.FromSeconds(1));

        Assert.False(cookie.TryRead(value, out _));
    }

    [Fact]
    public void WrongKey_IsRejected()
    {
        var value = new SsoStateCookie(Key, _time).Issue(Payload());

        Assert.False(new SsoStateCookie(Encoding.UTF8.GetBytes("another-key-another-key-another-key-0123"), _time).TryRead(value, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nodot")]
    [InlineData(".sig")]
    [InlineData("body.")]
    [InlineData("!!!.???")]
    public void Garbage_IsRejected(string? value) => Assert.False(new SsoStateCookie(Key, _time).TryRead(value, out _));
}
