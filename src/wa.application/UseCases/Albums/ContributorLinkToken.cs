using System.Security.Cryptography;
using System.Text;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-01 (F-ALB-003): the contributor link token — base64url of the 16-byte link row id followed by HMAC-SHA256 over <c>album-contributor:{id}</c>.
/// 48 bytes, so 64 URL-safe characters without padding. Stateless: expiry, revocation and name live on the row, and the token itself is never stored or logged.
/// </summary>
public static class ContributorLinkToken
{
    private const int IdBytes = 16;
    private const int TokenBytes = IdBytes + HMACSHA256.HashSizeInBytes;
    private const int TokenLength = 64;

    /// <summary>Builds the token of one link row.</summary>
    /// <param name="id">The link row id.</param>
    /// <param name="key">Secret key bytes used to sign.</param>
    /// <returns>The 64-character URL-safe token.</returns>
    public static string Create(Guid id, byte[] key)
    {
        var bytes = new byte[TokenBytes];
        id.ToByteArray().CopyTo(bytes, 0);
        Sign(id, key).CopyTo(bytes, IdBytes);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Verifies a token and returns the link row id.</summary>
    /// <param name="token">Token taken from the request; may be null.</param>
    /// <param name="key">Secret key bytes the token must have been signed with.</param>
    /// <returns>The row id, or null when the token is missing, malformed or its signature does not match.</returns>
    public static Guid? Read(string? token, byte[] key)
    {
        if (token is null || token.Length != TokenLength) return null;

        Span<byte> bytes = stackalloc byte[TokenBytes];
        if (!Convert.TryFromBase64String(token.Replace('-', '+').Replace('_', '/'), bytes, out var written) || written != TokenBytes) return null;

        var id = new Guid(bytes[..IdBytes]);
        return CryptographicOperations.FixedTimeEquals(bytes[IdBytes..], Sign(id, key)) ? id : null; // constant time (TA-9.6)
    }

    private static byte[] Sign(Guid id, byte[] key) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"album-contributor:{id:n}"));
}
