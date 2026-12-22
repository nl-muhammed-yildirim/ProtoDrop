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

    [Fact]
    public void StoredValues_AreZeroAndOne() // matches the column comment "0 Active, 1 Closed"
    {
        Assert.Equal((byte)0, AlbumStatus.Active);
        Assert.Equal((byte)1, AlbumStatus.Closed);
    }
}
