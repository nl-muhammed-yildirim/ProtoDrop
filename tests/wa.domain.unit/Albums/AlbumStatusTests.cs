namespace wa.domain.unit.Albums;

/// <summary>US-034-01: the stored album status bytes and their wire names.</summary>
public class AlbumStatusTests
{
    [Fact]
    public void WireName_MapsStoredBytes()
    {
        Assert.Equal("active", AlbumStatus.WireName(AlbumStatus.Active));
        Assert.Equal("closed", AlbumStatus.WireName(AlbumStatus.Closed));
    }

    [Theory]
    [InlineData("active", AlbumStatus.Active)]
    [InlineData("closed", AlbumStatus.Closed)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("Closed", null)]
    [InlineData("open", null)]
    [InlineData(" active", null)]
    public void FromWireName_ParsesExactWireNamesOnly(string? wire, byte? expected) =>
        Assert.Equal(expected, AlbumStatus.FromWireName(wire));

    [Fact]
    public void StoredValues_AreZeroAndOne() // matches the column comment "0 Active, 1 Closed"
    {
        Assert.Equal((byte)0, AlbumStatus.Active);
        Assert.Equal((byte)1, AlbumStatus.Closed);
    }
}
