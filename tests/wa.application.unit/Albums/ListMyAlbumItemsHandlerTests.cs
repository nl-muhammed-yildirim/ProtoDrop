using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>T-036-02-02 (AC1, AC4): the owner's page of an album's items, without a password.</summary>
public class ListMyAlbumItemsHandlerTests
{
    private readonly Album _album = new()
    {
        Id = Guid.NewGuid(),
        OwnerAppUserId = Guid.NewGuid(),
        Title = "Holiday",
        Status = AlbumStatus.Active,
        LinkId = wa.domain.ValueObjects.LinkId.Mint().Value
    };

    private readonly List<AlbumItem> _items = [];

    private AlbumItem Add(int sortOrder)
    {
        var item = new AlbumItem { Id = Guid.NewGuid(), AlbumId = _album.Id, BlobRefId = Guid.NewGuid(), OriginalName = $"f{sortOrder}", SortOrder = sortOrder, ContentType = "image/jpeg", SizeBytes = 10 };
        _items.Add(item);
        return item;
    }

    private (ListMyAlbumItemsHandler Handler, StubItemStore Items) Make()
    {
        var source = new StubContributionStore();
        source.Albums.Add(_album);
        var items = new StubItemStore(_items);
        return (new ListMyAlbumItemsHandler(source, items, new StubAlbumSasMinter()), items);
    }

    [Fact]
    public async Task Owner_PasswordAlbum_NoToken_CoverFirst() // AC1
    {
        _album.PasswordHash = "hash";
        var a = Add(1);
        var b = Add(2);
        _album.CoverBlobRefId = b.BlobRefId;
        var (handler, _) = Make();

        var r = await handler.Handle(new ListMyAlbumItemsQuery(_album.OwnerAppUserId, _album.Id, null, 25), CancellationToken.None);

        Assert.False(r.Gated);
        Assert.Equal([b.Id, a.Id], r.Items.Select(i => i.Id));
        Assert.True(r.Items[0].IsCover);
    }

    [Fact]
    public async Task ForeignOwner_Or_UnknownAlbum_NotFound_NoItemRead() // AC4
    {
        Add(1);
        var (handler, items) = Make();

        var foreign = await Assert.ThrowsAsync<AlbumContributionException>(() => handler.Handle(new ListMyAlbumItemsQuery(Guid.NewGuid(), _album.Id, null, 25), CancellationToken.None));
        var unknown = await Assert.ThrowsAsync<AlbumContributionException>(() => handler.Handle(new ListMyAlbumItemsQuery(_album.OwnerAppUserId, Guid.NewGuid(), null, 25), CancellationToken.None));

        Assert.Equal(AlbumContributionReason.NotFound, foreign.Reason);
        Assert.Equal(AlbumContributionReason.NotFound, unknown.Reason);
        Assert.Equal(0, items.Calls);
    }
}
