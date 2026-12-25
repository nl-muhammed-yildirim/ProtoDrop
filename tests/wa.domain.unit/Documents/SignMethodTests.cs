namespace wa.domain.unit.Documents;

/// <summary>US-031-01 (FR-031-1): the closed set of signature methods.</summary>
public class SignMethodTests
{
    [Fact]
    public void ByteValues_AreZeroOneTwo()
    {
        Assert.Equal(0, SignMethod.Draw);
        Assert.Equal(1, SignMethod.Type);
        Assert.Equal(2, SignMethod.Upload);
    }

    [Theory]
    [InlineData(SignMethod.Draw, "draw")]
    [InlineData(SignMethod.Type, "type")]
    [InlineData(SignMethod.Upload, "upload")]
    [InlineData((byte)9, "unknown")]
    public void WireName_MapsEveryValue(byte method, string expected) => Assert.Equal(expected, SignMethod.WireName(method));

    [Theory]
    [InlineData("draw", SignMethod.Draw)]
    [InlineData("type", SignMethod.Type)]
    [InlineData("upload", SignMethod.Upload)]
    public void TryParse_AcceptsExactlyTheThreeNames(string wire, byte expected)
    {
        Assert.True(SignMethod.TryParse(wire, out var method));
        Assert.Equal(expected, method);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("svg")]
    [InlineData("Draw")]
    [InlineData("UPLOAD")]
    public void TryParse_RejectsEverythingElse(string? wire) => Assert.False(SignMethod.TryParse(wire, out _));
}
