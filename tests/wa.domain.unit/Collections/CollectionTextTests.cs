using wa.domain;
using wa.domain.Collections;

namespace wa.domain.unit.Collections;

/// <summary>US-025-01 (EC-025-3, FR-025-1): collection text normalization, caps and status values.</summary>
public class CollectionTextTests
{
    [Fact]
    public void NormalizeTitle_CrLfRunBecomesOneSpace()
    {
        Assert.Equal("Client onboarding", CollectionText.NormalizeTitle("Client\r\nonboarding"));
        Assert.Equal("a b c", CollectionText.NormalizeTitle("a\n\n\r\rb\r\nc"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n ")]
    [InlineData("\r\n")]
    public void NormalizeTitle_EmptyAfterNormalization_ReturnsEmpty(string? raw)
    {
        Assert.Equal(string.Empty, CollectionText.NormalizeTitle(raw));
    }

    [Fact]
    public void NormalizeTitle_EmojiKeptByteIdentical()
    {
        const string title = "Team photos \U0001F4F8\U0001F680";
        Assert.Equal(title, CollectionText.NormalizeTitle(title));
    }

    [Fact]
    public void NormalizeTitle_TrimsEnds()
    {
        Assert.Equal("Hello", CollectionText.NormalizeTitle("  Hello \n"));
    }

    [Fact]
    public void NormalizeDescription_CrLfAndCrBecomeLf()
    {
        Assert.Equal("one\ntwo\nthree", CollectionText.NormalizeDescription("one\r\ntwo\rthree"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n  ")]
    public void NormalizeDescription_WhitespaceOnly_ReturnsNull(string? raw)
    {
        Assert.Null(CollectionText.NormalizeDescription(raw));
    }

    [Fact]
    public void Caps_AreEightyAndFiveHundred()
    {
        Assert.Equal(80, Collection.TitleMaxLength);
        Assert.Equal(500, Collection.DescriptionMaxLength);
    }

    [Fact]
    public void FieldSetupDefaults_NameOnEmailOffFilesOn() // FR-025-1
    {
        Assert.True(Collection.DefaultRequireName);
        Assert.False(Collection.DefaultRequireEmail);
        Assert.True(Collection.DefaultRequireFiles);
    }

    [Fact]
    public void CollectionStatus_ValuesAreZeroOneTwo()
    {
        Assert.Equal(0, CollectionStatus.Open);
        Assert.Equal(1, CollectionStatus.PastDue);
        Assert.Equal(2, CollectionStatus.Closed);
    }
}
