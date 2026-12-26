using wa.domain.Organizations;

namespace wa.domain.unit.Organizations;

/// <summary>US-040-01 (FR-040-1, EC-040-5): the pure slug rules.</summary>
public class OrgSlugTests
{
    [Theory]
    [InlineData("Acme Files", "acme-files")]
    [InlineData("  ACME -- files ", "acme-files")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    public void Normalize_Cases(string? input, string expected) => Assert.Equal(expected, OrgSlug.Normalize(input));

    [Theory]
    [InlineData("🚀 Acme Files!", "acme-files")]
    [InlineData("Acme Files", "acme-files")]
    [InlineData("!!", "")]
    public void FromName_Cases(string input, string expected) => Assert.Equal(expected, OrgSlug.FromName(input));

    [Fact]
    public void FromName_CutsToMaxLength_WithoutTrailingHyphen()
    {
        var slug = OrgSlug.FromName(new string('a', 31) + " bbbbbbbb");
        Assert.True(slug.Length <= Organization.SlugMaxLength);
        Assert.False(slug.EndsWith('-'));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(32, true)]
    [InlineData(33, false)]
    public void IsValid_Length(int length, bool expected) => Assert.Equal(expected, OrgSlug.IsValid(new string('a', length)));

    [Theory]
    [InlineData("acme_files")]
    [InlineData("Acme")]
    [InlineData(null)]
    public void IsValid_RejectsBadChars(string? slug) => Assert.False(OrgSlug.IsValid(slug));

    [Fact]
    public void Candidates_FirstThree_AreFilesOneEu() =>
        Assert.Equal(["acme-files", "acme-1", "acme-eu"], OrgSlug.Candidates("acme").Take(3));

    [Fact]
    public void Candidates_OfMaxLengthBase_StayValid()
    {
        var all = OrgSlug.Candidates(new string('a', 32));
        Assert.NotEmpty(all);
        Assert.All(all, c => Assert.True(OrgSlug.IsValid(c) && !c.EndsWith('-')));
        var hyphenBase = OrgSlug.Candidates(new string('a', 25) + "-" + new string('b', 6));
        Assert.All(hyphenBase, c => Assert.True(OrgSlug.IsValid(c)));
    }
}
