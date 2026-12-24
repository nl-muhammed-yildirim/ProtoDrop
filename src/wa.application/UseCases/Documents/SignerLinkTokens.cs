namespace wa.application.UseCases.Documents;

/// <summary>Holds the signing key so handlers do not read configuration. Registered as a singleton.</summary>
/// <param name="key">UTF-8 bytes of <c>Wa:Jwt:Secret</c>.</param>
public sealed class SignerLinkTokens(byte[] key)
{
    private readonly byte[] _key = key;

    /// <summary>Builds the token of one signer; see <see cref="SignerLinkToken.Create"/>.</summary>
    /// <param name="recipientId">The document recipient row id.</param>
    /// <returns>The URL-safe token.</returns>
    public string Create(Guid recipientId) => SignerLinkToken.Create(recipientId, _key);

    /// <summary>Verifies a token; see <see cref="SignerLinkToken.Read"/>.</summary>
    /// <param name="token">Token from the request; may be null.</param>
    /// <returns>The recipient id, or null.</returns>
    public Guid? Read(string? token) => SignerLinkToken.Read(token, _key);
}
