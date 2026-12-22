using wa.application.UseCases.Albums;

namespace wa.application.unit.Albums;

/// <summary>US-036-01 (D-38): the contributor link token.</summary>
public class ContributorLinkTokenTests
{
    private static readonly ContributorLinkTokens Tokens = new(AlbumWorld.Key);

    [Fact]
    public void RoundTrip_UrlSafe64Chars()
    {
        var id = Guid.NewGuid();

        var token = ContributorLinkToken.Create(id, AlbumWorld.Key);

        Assert.Matches("^[A-Za-z0-9_-]{64}$", token);
        Assert.Equal(id, Tokens.Read(token));
    }

    [Fact]
    public void Tampered_OtherKey_Missing_OrWrongLength_Null()
    {
        var token = ContributorLinkToken.Create(Guid.NewGuid(), AlbumWorld.Key);
        var changed = (token[0] == 'A' ? 'B' : 'A') + token[1..];

        Assert.Null(Tokens.Read(changed));
        Assert.Null(new ContributorLinkTokens("another-secret-another-secret-another-secret"u8.ToArray()).Read(token));
        Assert.Null(Tokens.Read(null));
        Assert.Null(Tokens.Read(""));
        Assert.Null(Tokens.Read(token[..^1]));
        Assert.Null(Tokens.Read(token + "A"));
    }
}
