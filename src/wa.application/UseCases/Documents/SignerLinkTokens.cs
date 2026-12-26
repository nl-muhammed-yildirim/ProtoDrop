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

    /// <summary>Builds the personal final-document token of one party; see <see cref="FinalLinkToken.Create"/>.</summary>
    /// <param name="documentId">The document the link opens.</param>
    /// <param name="partyId">The recipient row id of a signer, or the owner's user id.</param>
    /// <returns>The URL-safe token.</returns>
    public string CreateFinal(Guid documentId, Guid partyId) => FinalLinkToken.Create(documentId, partyId, _key);

    /// <summary>Verifies a personal final-document token; see <see cref="FinalLinkToken.Read"/>.</summary>
    /// <param name="token">Token from the request; may be null.</param>
    /// <param name="documentId">The document the token must belong to.</param>
    /// <returns>The party id, or null.</returns>
    public Guid? ReadFinal(string? token, Guid documentId) => FinalLinkToken.Read(token, documentId, _key);
}
