using wa.domain.Collections;

namespace wa.domain.unit.Collections;

/// <summary>US-068-03 (D-34, AC-068-3.2, AC-068-3.3): which collector name the public may see.</summary>
public class PublicCollectorNameTests
{
    [Fact]
    public void CustomName_IsReturnedTrimmed()
    {
        Assert.Equal("Ana", PublicCollectorName.Resolve("  Ana  ", "ana.k@x.com", false));
    }

    [Theory]
    [InlineData("ana.k", "ana.k@x.com")]
    [InlineData("Ana.K", "ana.k@x.com")]
    [InlineData(" ANA.K ", "ana.k@x.com")]
    [InlineData("ana.k", " Ana.K@x.com ")]
    public void NameFromTheEmail_IsNull(string name, string email)
    {
        Assert.Null(PublicCollectorName.Resolve(name, email, false));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_IsNull(string? name)
    {
        Assert.Null(PublicCollectorName.Resolve(name, "ana.k@x.com", false));
    }

    [Theory]
    [InlineData("ana.k@x.com")]
    [InlineData("Ana (other@y.org)")]
    [InlineData("@ana a@b")]
    public void NameContainingAnEmailAddress_IsNull(string name)
    {
        Assert.Null(PublicCollectorName.Resolve(name, "priya@x.com", false));
    }

    [Theory]
    [InlineData("@studio")]
    [InlineData("Ana @ Studio")]
    [InlineData("Ana@")]
    public void AtSignThatIsNotAnAddress_IsKept(string name)
    {
        Assert.Equal(name, PublicCollectorName.Resolve(name, "priya@x.com", false));
    }

    [Fact]
    public void NameThatOnlyStartsWithTheLocalPart_IsKept()
    {
        Assert.Equal("ana.kaya", PublicCollectorName.Resolve("ana.kaya", "ana.k@x.com", false));
    }

    [Fact]
    public void DeletedAccount_IsNull_EvenWithACustomName()
    {
        Assert.Null(PublicCollectorName.Resolve("Ana", "ana.k@x.com", true));
    }
}
