using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace wa.application.UseCases.Sso;

/// <summary>
/// Codec of the <c>wa.sso.state</c> cookie (D9): <c>Base64Url(payloadJson) + "." + Base64Url(HMACSHA256(key, "wa.sso.state|" + Base64Url(payloadJson)))</c>. Signed, not encrypted.
/// The key is the UTF-8 bytes of <c>Wa:Jwt:Secret</c>; the prefix separates this MAC from the other tokens signed with that key.
/// </summary>
/// <param name="key">UTF-8 bytes of <c>Wa:Jwt:Secret</c>.</param>
/// <param name="time">Clock for the expiry check.</param>
public sealed class SsoStateCookie(byte[] key, TimeProvider time)
{
    /// <summary>Cookie name.</summary>
    public const string CookieName = "wa.sso.state";

    /// <summary>Cookie path: only the SSO routes receive it.</summary>
    public const string CookiePath = "/api/v1/auth/sso/oidc/";

    /// <summary>Lifetime of the cookie and of the state it carries (EC-038-6).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private const string MacPrefix = "wa.sso.state|";
    private readonly byte[] _key = key;
    private readonly TimeProvider _time = time;

    /// <summary>Gets the clock the cookie uses to stamp and check expiry.</summary>
    public TimeProvider Time => _time;

    /// <summary>Serializes and signs the payload.</summary>
    /// <param name="payload">The payload; its <see cref="SsoStatePayload.Exp"/> is already set.</param>
    /// <returns>The cookie value.</returns>
    public string Issue(SsoStatePayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var body = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload));
        return body + "." + Base64Url.EncodeToString(Sign(body));
    }

    /// <summary>Verifies the signature and the expiry and reads the payload.</summary>
    /// <param name="value">Cookie value from the request; may be null.</param>
    /// <param name="payload">The payload when the method returns true.</param>
    /// <returns>True when the value is well formed, correctly signed and not expired.</returns>
    public bool TryRead(string? value, out SsoStatePayload payload)
    {
        payload = null!;
        if (string.IsNullOrEmpty(value)) return false;
        var dot = value.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == value.Length - 1) return false;
        var body = value[..dot];
        try
        {
            var sig = Base64Url.DecodeFromChars(value.AsSpan(dot + 1));
            if (!CryptographicOperations.FixedTimeEquals(sig, Sign(body))) return false;
            var parsed = JsonSerializer.Deserialize<SsoStatePayload>(Base64Url.DecodeFromChars(body));
            if (parsed is null || parsed.V != 1 || parsed.Slug is null || parsed.Mode is null || parsed.State is null || parsed.Nonce is null || parsed.Cv is null) return false;
            if (_time.GetUtcNow().ToUnixTimeSeconds() >= parsed.Exp) return false;
            payload = parsed;
            return true;
        }
        catch (FormatException) { return false; }
        catch (JsonException) { return false; }
    }

    private byte[] Sign(string body) => HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(MacPrefix + body));
}
