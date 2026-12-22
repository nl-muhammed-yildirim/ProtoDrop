namespace wa.application.UseCases.Albums;

/// <summary>Holds the signing key so handlers do not read configuration. Registered as a singleton.</summary>
/// <param name="key">UTF-8 bytes of <c>Wa:Jwt:Secret</c>.</param>
public sealed class ContributorLinkTokens(byte[] key)
{
    private readonly byte[] _key = key;

    /// <summary>Builds the token of one link row; see <see cref="ContributorLinkToken.Create"/>.</summary>
    /// <param name="id">The link row id.</param>
    /// <returns>The URL-safe token.</returns>
    public string Create(Guid id) => ContributorLinkToken.Create(id, _key);

    /// <summary>Verifies a token; see <see cref="ContributorLinkToken.Read"/>.</summary>
    /// <param name="token">Token from the request; may be null.</param>
    /// <returns>The link row id, or null.</returns>
    public Guid? Read(string? token) => ContributorLinkToken.Read(token, _key);
}
