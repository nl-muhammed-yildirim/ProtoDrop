using wa.application.unit.Privacy;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-035-02 (FR-035-2, FR-034-2): the album has no expiry — no CLR member and no mapped property named *Expire*.</summary>
public class AlbumNoExpiryModelTests
{
    [Fact]
    public void Album_HasNoExpiryProperty_InClrTypeOrEfModel()
    {
        Assert.DoesNotContain(typeof(Album).GetProperties(), p => p.Name.Contains("Expire", StringComparison.OrdinalIgnoreCase));

        var entity = PiiConvention.Model().FindEntityType(typeof(Album));
        Assert.NotNull(entity);
        Assert.NotNull(entity.FindProperty(nameof(Album.LinkId))); // guard: the model really maps Album
        Assert.DoesNotContain(entity.GetProperties(), p => p.Name.Contains("Expire", StringComparison.OrdinalIgnoreCase));
    }
}
