using System.Text;
using wa.application.UseCases.Documents;

namespace wa.application.unit.Documents;

/// <summary>US-033-02 (D-40, TA-9.6): the personal final-document token is bound to its document and is not a signer token.</summary>
public class FinalLinkTokenTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("unit-test-secret-0123456789abcdef0123456789abcdef");
    private static readonly Guid DocId = Guid.NewGuid();
    private static readonly Guid PartyId = Guid.NewGuid();

    [Fact]
    public void RoundTrip_UrlSafe64Chars()
    {
        var token = FinalLinkToken.Create(DocId, PartyId, Key);

        Assert.Equal(64, token.Length);
        Assert.Matches("^[A-Za-z0-9_-]{64}$", token);
        Assert.Equal(PartyId, FinalLinkToken.Read(token, DocId, Key));
    }

    [Fact]
    public void OtherDocument_OtherKey_Tampered_WrongLength_Null()
    {
        var token = FinalLinkToken.Create(DocId, PartyId, Key);
        var tampered = (token[0] == 'A' ? 'B' : 'A') + token[1..];

        Assert.Null(FinalLinkToken.Read(token, Guid.NewGuid(), Key));
        Assert.Null(FinalLinkToken.Read(token, DocId, Encoding.UTF8.GetBytes("another-secret-0123456789abcdef0123456789abcdef")));
        Assert.Null(FinalLinkToken.Read(tampered, DocId, Key));
        Assert.Null(FinalLinkToken.Read(token[..63], DocId, Key));
        Assert.Null(FinalLinkToken.Read(null, DocId, Key));
    }

    [Fact]
    public void SignerToken_IsNotAFinalToken_AndBack()
    {
        var tokens = new SignerLinkTokens(Key);

        Assert.Null(tokens.ReadFinal(tokens.Create(PartyId), DocId));
        Assert.Null(tokens.Read(tokens.CreateFinal(DocId, PartyId)));
        Assert.Equal(PartyId, tokens.ReadFinal(tokens.CreateFinal(DocId, PartyId), DocId));
    }
}
