using System.Text;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Transfers;

namespace wa.application.unit.Albums;

/// <summary>US-036-02 (AC-036-1/2, EC-034-3, EC-036-1): the anonymous album item page.</summary>
public class ListAlbumItemsHandlerTests
{
    private static readonly UnlockTokenService Tokens = new(Encoding.UTF8.GetBytes("unit-test-key"), () => new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero));

    private readonly Album _album = new()
    {
        Id = Guid.NewGuid(),
        Title = "Holiday",
        Status = AlbumStatus.Active,
        LinkId = wa.domain.ValueObjects.LinkId.Mint().Value
    };

    private readonly List<AlbumItem> _items = [];

    private AlbumItem Add(int sortOrder, string type = "image/jpeg", string? name = null)
    {
        var item = new AlbumItem
        {
            Id = Guid.NewGuid(),
            AlbumId = _album.Id,
            BlobRefId = Guid.NewGuid(),
            OriginalName = name ?? $"f{sortOrder}",
            SortOrder = sortOrder,
            ContentType = type,
            SizeBytes = 10
        };
        _items.Add(item);
        return item;
    }

    private (ListAlbumItemsHandler Handler, StubItemStore Items) Make(Album? album = null)
    {
        var source = new StubContributionStore();
        source.Albums.Add(album ?? _album);
        var items = new StubItemStore(_items);
        return (new ListAlbumItemsHandler(new StubAlbumStore(source), items, Tokens, new StubAlbumSasMinter()), items);
    }

    private static ListAlbumItemsQuery Query(string linkId, string? token = null, string? cursor = null, int limit = 25) => new(linkId, token, cursor, limit);

    [Theory]
    [InlineData("short")]
    [InlineData("")]
    public async Task Malformed_Or_Unknown_Link_Null(string linkId)
    {
        var (handler, items) = Make();

        Assert.Null(await handler.Handle(Query(linkId), CancellationToken.None));
        Assert.Null(await handler.Handle(Query(wa.domain.ValueObjects.LinkId.Mint().Value), CancellationToken.None));
        Assert.Equal(0, items.Calls);
    }

    [Fact]
    public async Task PasswordAlbum_NoToken_Gated_NoStoreRead()
    {
        _album.PasswordHash = "hash";
        Add(1);
        var (handler, items) = Make();

        var r = await handler.Handle(Query(_album.LinkId), CancellationToken.None);

        Assert.True(r!.Gated);
        Assert.Empty(r.Items);
        Assert.Equal(0, items.Calls);
    }

    [Fact]
    public async Task PasswordAlbum_ValidToken_Lists()
    {
        _album.PasswordHash = "hash";
        Add(1);
        var (handler, _) = Make();

        var r = await handler.Handle(Query(_album.LinkId, Tokens.Mint(AlbumUnlockSubject.For(_album.Id))), CancellationToken.None);

        Assert.False(r!.Gated);
        Assert.Single(r.Items);
    }

    [Fact]
    public async Task CoverBlobRef_First_WithIsCover_ThenSortOrder() // AC1
    {
        var a = Add(1);
        var b = Add(2);
        var c = Add(3);
        _album.CoverBlobRefId = c.BlobRefId;
        var (handler, _) = Make();

        var r = await handler.Handle(Query(_album.LinkId), CancellationToken.None);

        Assert.Equal([c.Id, a.Id, b.Id], r!.Items.Select(i => i.Id));
        Assert.Equal([true, false, false], r.Items.Select(i => i.IsCover));
        Assert.Null(r.NextCursor);
    }

    [Fact]
    public async Task CoverDeleted_FirstItemIsCover() // EC-034-3
    {
        var a = Add(2);
        Add(5);
        _album.CoverBlobRefId = Guid.NewGuid(); // points at no live item

        var r = await Make().Handler.Handle(Query(_album.LinkId), CancellationToken.None);

        Assert.Equal(a.Id, r!.Items[0].Id);
        Assert.True(r.Items[0].IsCover);
        Assert.Equal(1, r.Items.Count(i => i.IsCover));
    }

    [Fact]
    public async Task SecondPage_ExcludesCover_ContinuesAfterCursor()
    {
        var items = Enumerable.Range(1, 5).Select(n => Add(n)).ToList();
        _album.CoverBlobRefId = items[3].BlobRefId; // item 4 is the cover
        var (handler, _) = Make();

        var first = await handler.Handle(Query(_album.LinkId, limit: 2), CancellationToken.None);
        var second = await handler.Handle(Query(_album.LinkId, cursor: first!.NextCursor, limit: 2), CancellationToken.None);
        var third = await handler.Handle(Query(_album.LinkId, cursor: second!.NextCursor, limit: 2), CancellationToken.None);

        Assert.Equal([items[3].Id, items[0].Id], first.Items.Select(i => i.Id));
        Assert.Equal([items[1].Id, items[2].Id], second.Items.Select(i => i.Id));
        Assert.Equal([items[4].Id], third!.Items.Select(i => i.Id));
        Assert.Null(third.NextCursor);
        Assert.DoesNotContain(second.Items.Concat(third.Items), i => i.IsCover);
    }

    [Fact]
    public async Task LimitOne_CoverOnly_NextCursorStartsAtBeginning()
    {
        var a = Add(1);
        var b = Add(2);
        _album.CoverBlobRefId = b.BlobRefId;
        var (handler, _) = Make();

        var first = await handler.Handle(Query(_album.LinkId, limit: 1), CancellationToken.None);
        var second = await handler.Handle(Query(_album.LinkId, cursor: first!.NextCursor, limit: 1), CancellationToken.None);

        Assert.Equal(b.Id, first.Items.Single().Id);
        Assert.Equal(a.Id, second!.Items.Single().Id);
    }

    [Fact]
    public async Task NonImage_NoThumbUrl() // EC-036-1
    {
        Add(1, "application/pdf", "doc.pdf");
        Add(2, "image/png");
        Add(3, "video/mp4");
        Add(4, "application/octet-stream");

        var r = await Make().Handler.Handle(Query(_album.LinkId), CancellationToken.None);

        Assert.Equal([false, true, true, false], r!.Items.Select(i => i.ThumbUrl is not null));
        Assert.Equal("doc.pdf", r.Items[0].Name);
    }

    [Fact]
    public async Task Empty_NoItems_NoCursor() // AC2
    {
        var r = await Make().Handler.Handle(Query(_album.LinkId), CancellationToken.None);

        Assert.False(r!.Gated);
        Assert.Empty(r.Items);
        Assert.Null(r.NextCursor);
    }

    [Fact]
    public async Task BadCursor_Throws_CursorFormatException()
    {
        Add(1);

        await Assert.ThrowsAsync<CursorFormatException>(() => Make().Handler.Handle(Query(_album.LinkId, cursor: "!!not-a-cursor"), CancellationToken.None));
    }
}
