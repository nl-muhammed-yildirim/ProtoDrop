using System.Security.Cryptography;
using System.Text;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-030-01 (D-40): the signer link token — base64url of the 16-byte recipient id followed by HMAC-SHA256 over <c>document-signer:{id}</c>.
/// 48 bytes, so 64 URL-safe characters without padding. Stateless: validity comes from the recipient and document state
/// (Pending and not Voided), and the token itself is never stored or logged.
/// </summary>
public static class SignerLinkToken
{
    private const int IdBytes = 16;
    private const int TokenBytes = IdBytes + HMACSHA256.HashSizeInBytes;
    private const int TokenLength = 64;

    /// <summary>Builds the token of one signer.</summary>
    /// <param name="recipientId">The document recipient row id.</param>
    /// <param name="key">Secret key bytes used to sign.</param>
    /// <returns>The 64-character URL-safe token.</returns>
    public static string Create(Guid recipientId, byte[] key)
    {
        var bytes = new byte[TokenBytes];
        recipientId.ToByteArray().CopyTo(bytes, 0);
        Sign(recipientId, key).CopyTo(bytes, IdBytes);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Verifies a token and returns the recipient id.</summary>
    /// <param name="token">Token taken from the request; may be null.</param>
    /// <param name="key">Secret key bytes the token must have been signed with.</param>
    /// <returns>The recipient id, or null when the token is missing, malformed or its signature does not match.</returns>
    public static Guid? Read(string? token, byte[] key)
    {
        if (token is null || token.Length != TokenLength) return null;

        Span<byte> bytes = stackalloc byte[TokenBytes];
        if (!Convert.TryFromBase64String(token.Replace('-', '+').Replace('_', '/'), bytes, out var written) || written != TokenBytes) return null;

        var id = new Guid(bytes[..IdBytes]);
        return CryptographicOperations.FixedTimeEquals(bytes[IdBytes..], Sign(id, key)) ? id : null; // constant time (TA-9.6)
    }

    private static byte[] Sign(Guid id, byte[] key) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"document-signer:{id:n}"));
}
