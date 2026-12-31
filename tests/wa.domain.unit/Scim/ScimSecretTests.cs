using System.Text.RegularExpressions;
using wa.domain.Scim;

namespace wa.domain.unit.Scim;

/// <summary>US-039-03 (FR-039-2): format, hash and comparison of the SCIM secret.</summary>
public partial class ScimSecretTests
{
    [GeneratedRegex("^scim_[0-9a-f]{64}$")]
    private static partial Regex Shape();

    [Fact]
    public void Generate_GivesPrefixAnd64LowercaseHex_AndDiffers()
    {
        var a = ScimSecret.Generate();
        var b = ScimSecret.Generate();
        Assert.Matches(Shape(), a);
        Assert.Equal(69, a.Length);
        Assert.NotEqual(a, b);
        Assert.True(ScimSecret.IsWellFormed(a));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("scim_abc")]
    [InlineData("xxxxx0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("scim_ZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZ")]
    public void IsWellFormed_RejectsBadShapes(string? s) => Assert.False(ScimSecret.IsWellFormed(s));

    [Fact]
    public void Hash_Is32Bytes_AndStable()
    {
        var s = ScimSecret.Generate();
        var h = ScimSecret.Hash(s);
        Assert.Equal(32, h.Length);
        Assert.Equal(h, ScimSecret.Hash(s));
    }

    [Fact]
    public void Matches_TrueForSame_FalseForOtherOrNull()
    {
        var h = ScimSecret.Hash(ScimSecret.Generate());
        Assert.True(ScimSecret.Matches(h, (byte[])h.Clone()));
        Assert.False(ScimSecret.Matches(h, ScimSecret.Hash(ScimSecret.Generate())));
        Assert.False(ScimSecret.Matches(h, null));
        Assert.False(ScimSecret.Matches(new byte[32], null));
    }

    [Fact]
    public void Constants_MatchSpec()
    {
        Assert.Equal(TimeSpan.FromHours(24), ScimSecret.RotationGrace);
        Assert.Equal(TimeSpan.FromDays(7), ScimSecret.StaleAfter);
    }
}
