using wa.application.UseCases.Documents;

namespace wa.application.unit.Documents;

/// <summary>US-030-01 (FR-030-1, EC-030-1, EC-030-3): the signer list rules.</summary>
public class DocumentSignersTests
{
    [Fact]
    public void KeepsOrder_TrimsAndLowerCases()
    {
        var result = DocumentSigners.Normalize([" Bo@Example.com ", "ANA@example.com"]);

        Assert.Equal(["bo@example.com", "ana@example.com"], result);
    }

    [Fact]
    public void EmptyItems_AreDropped_OrderHasNoGaps()
    {
        var result = DocumentSigners.Normalize(["a@example.com", "", null, "  ", "b@example.com"]);

        Assert.Equal(["a@example.com", "b@example.com"], result);
    }

    [Fact]
    public void Duplicates_AreKept() // EC-030-3
    {
        var result = DocumentSigners.Normalize(["a@example.com", "A@example.com"]);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Empty_Throws_SignersField()
    {
        var ex = Assert.Throws<DocumentValidationException>(() => DocumentSigners.Normalize(["", null]));

        Assert.Equal("signers", ex.Field);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("Ana <a@example.com>")]
    [InlineData("a@example.com, b@example.com")]
    public void Invalid_Throws_SignersField(string bad)
    {
        var ex = Assert.Throws<DocumentValidationException>(() => DocumentSigners.Normalize(["ok@example.com", bad]));

        Assert.Equal("signers", ex.Field);
    }
}
