using wa.application.UseCases.Albums;

namespace wa.application.unit.Albums;

/// <summary>US-036-01: the owner's album detail.</summary>
public class GetMyAlbumHandlerTests
{
    private readonly AlbumWorld _w = new();

    private Task<GetMyAlbumResult> Get(Guid owner) =>
        new GetMyAlbumHandler(_w.Store, _w.Limits).Handle(new GetMyAlbumQuery(owner, _w.Album.Id), CancellationToken.None);

    [Fact]
    public async Task Owner_GetsCountsAndLimits()
    {
        _w.Store.Totals[_w.Album.Id] = new AlbumTotals(3, 1234);
        _w.Limits.Limits.MaxEmails = 7;

        var r = await Get(_w.Album.OwnerAppUserId);

        Assert.Equal((3, 1234L, _w.Limits.Limits.MaxSingleFile), (r.ItemCount, r.SizeBytes, r.MaxSingleFile));
        Assert.Equal(7, r.MaxEmails);
        Assert.Equal("abcd2345", r.LinkId);
    }

    [Fact]
    public async Task EmptyAlbum_Zero()
    {
        var r = await Get(_w.Album.OwnerAppUserId);

        Assert.Equal((0, 0L), (r.ItemCount, r.SizeBytes));
    }

    [Fact]
    public async Task OtherUser_NotFound()
    {
        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Get(Guid.NewGuid()));

        Assert.Equal(AlbumContributionReason.NotFound, ex.Reason);
    }
}
