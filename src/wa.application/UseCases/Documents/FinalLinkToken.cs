using System.Security.Cryptography;
using System.Text;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-033-02 (D-40): the personal final-document link token — base64url of the 16-byte party id followed by HMAC-SHA256 over
/// <c>document-final:{documentId}:{partyId}</c>. 48 bytes, so 64 URL-safe characters without padding. The party id is the recipient row id of a
/// signer, or the owner's user id for the sender. The HMAC binds the document, so a token never opens another document. Stateless and never stored or logged.
/// </summary>
public static class FinalLinkToken
{
    private const int IdBytes = 16;
    private const int TokenBytes = IdBytes + HMACSHA256.HashSizeInBytes;
    private const int TokenLength = 64;

    /// <summary>Builds the token of one party.</summary>
    /// <param name="documentId">The document the link opens.</param>
    /// <param name="partyId">The recipient row id of a signer, or the owner's user id.</param>
    /// <param name="key">Secret key bytes used to sign.</param>
    /// <returns>The 64-character URL-safe token.</returns>
    public static string Create(Guid documentId, Guid partyId, byte[] key)
    {
        var bytes = new byte[TokenBytes];
        partyId.ToByteArray().CopyTo(bytes, 0);
        Sign(documentId, partyId, key).CopyTo(bytes, IdBytes);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Verifies a token and returns the party id.</summary>
    /// <param name="token">Token taken from the request; may be null.</param>
    /// <param name="documentId">The document the token must have been made for.</param>
    /// <param name="key">Secret key bytes the token must have been signed with.</param>
    /// <returns>The party id, or null when the token is missing, malformed, made for another document or its signature does not match.</returns>
    public static Guid? Read(string? token, Guid documentId, byte[] key)
    {
        if (token is null || token.Length != TokenLength) return null;

        Span<byte> bytes = stackalloc byte[TokenBytes];
        if (!Convert.TryFromBase64String(token.Replace('-', '+').Replace('_', '/'), bytes, out var written) || written != TokenBytes) return null;

        var partyId = new Guid(bytes[..IdBytes]);
        return CryptographicOperations.FixedTimeEquals(bytes[IdBytes..], Sign(documentId, partyId, key)) ? partyId : null; // constant time (TA-9.6)
    }

    private static byte[] Sign(Guid documentId, Guid partyId, byte[] key)
        => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"document-final:{documentId:n}:{partyId:n}"));
}
