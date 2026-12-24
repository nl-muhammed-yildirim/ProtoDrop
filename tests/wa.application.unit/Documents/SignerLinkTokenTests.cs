using wa.application.UseCases.Albums;
using wa.application.UseCases.Documents;

namespace wa.application.unit.Documents;

/// <summary>US-030-01 (D-40): the signer link token.</summary>
public class SignerLinkTokenTests
{
    private static readonly byte[] Key = "unit-test-secret-0123456789abcdef0123456789abcdef"u8.ToArray();
    private static readonly SignerLinkTokens Tokens = new(Key);

    [Fact]
    public void RoundTrip_UrlSafe64Chars()
    {
        var id = Guid.NewGuid();

        var token = Tokens.Create(id);

        Assert.Matches("^[A-Za-z0-9_-]{64}$", token);
        Assert.Equal(id, Tokens.Read(token));
    }

    [Fact]
    public void Tampered_OtherKey_Missing_OrWrongLength_Null()
    {
        var token = Tokens.Create(Guid.NewGuid());
        var changed = (token[0] == 'A' ? 'B' : 'A') + token[1..];

        Assert.Null(Tokens.Read(changed));
        Assert.Null(new SignerLinkTokens("another-secret-another-secret-another-secret"u8.ToArray()).Read(token));
        Assert.Null(Tokens.Read(null));
        Assert.Null(Tokens.Read(""));
        Assert.Null(Tokens.Read(token[..^1]));
        Assert.Null(Tokens.Read(token + "A"));
    }

    [Fact]
    public void AlbumContributorToken_IsNotASignerToken()
    {
        var album = ContributorLinkToken.Create(Guid.NewGuid(), Key);

        Assert.Null(Tokens.Read(album));
    }

    [Fact]
    public void SignerToken_IsNotAContributorToken()
    {
        var token = Tokens.Create(Guid.NewGuid());

        Assert.Null(ContributorLinkToken.Read(token, Key));
    }
}
