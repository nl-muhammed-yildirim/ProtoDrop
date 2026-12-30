using wa.application.UseCases.Albums;
using wa.domain;
using wa.domain.Transfers;

namespace wa.application.unit.Albums;

/// <summary>US-034-01: My Albums keyset paging (TA-4.1.4).</summary>
public class ListMyAlbumsHandlerTests
{
    private static readonly Guid Owner = Guid.NewGuid();

    [Fact]
    public async Task MoreRowsThanLimit_ReturnsLimit_AndNextCursorOfLastReturned()
    {
        var rows = Rows(3);
        var store = new StubStore(rows);

        var result = await Handler(store).Handle(new ListMyAlbumsQuery(Owner, null, 2), CancellationToken.None);

        Assert.Equal(3, store.LastTake); // limit + 1
        Assert.Equal(2, result.Items.Count);
        Assert.Equal(rows[0].Id, result.Items[0].Id);
        Assert.Equal(CursorCodec.Encode(rows[1].CreatedAtUtc, rows[1].Id), result.NextCursor);
        Assert.All(result.Items, i => Assert.Equal((0, 0L), (i.ItemCount, i.SizeBytes)));
    }

    [Fact]
    public async Task ItemCountsAndSizes_ComeFromTheItems_ZeroWithoutAny()
    {
        var rows = Rows(2);
        var totals = new StubContributionStore();
        totals.Totals[rows[0].Id] = new AlbumTotals(2, 300);

        var result = await Handler(new StubStore(rows), totals).Handle(new ListMyAlbumsQuery(Owner, null, 25), CancellationToken.None);

        Assert.Equal((2, 300L), (result.Items[0].ItemCount, result.Items[0].SizeBytes));
        Assert.Equal((0, 0L), (result.Items[1].ItemCount, result.Items[1].SizeBytes));
    }

    [Fact]
    public async Task MaxSizeBytes_CarriedOnRow()
    {
        var rows = Rows(2);
        rows[0].MaxSizeBytes = 2048;

        var result = await Handler(new StubStore(rows)).Handle(new ListMyAlbumsQuery(Owner, null, 25), CancellationToken.None);

        Assert.Equal((2048L, (long?)null), (result.Items[0].MaxSizeBytes, result.Items[1].MaxSizeBytes));
    }

    [Fact]
    public async Task LastPage_NextCursorNull()
    {
        var result = await Handler(new StubStore(Rows(2))).Handle(new ListMyAlbumsQuery(Owner, null, 2), CancellationToken.None);

        Assert.Equal(2, result.Items.Count);
        Assert.Null(result.NextCursor);
    }

    [Fact]
    public async Task Cursor_IsDecodedAndPassedToStore()
    {
        var store = new StubStore([]);
        var at = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var id = Guid.NewGuid();

        await Handler(store).Handle(new ListMyAlbumsQuery(Owner, CursorCodec.Encode(at, id), 25), CancellationToken.None);

        Assert.Equal((at, id), (store.AfterUtc, store.AfterId));
    }

    [Fact]
    public async Task MalformedCursor_Throws()
    {
        await Assert.ThrowsAsync<CursorFormatException>(() => Handler(new StubStore([])).Handle(new ListMyAlbumsQuery(Owner, "###", 25), CancellationToken.None));
    }

    private static ListMyAlbumsHandler Handler(StubStore store, StubContributionStore? totals = null, StubItemStore? items = null)
        => new(store, totals ?? new StubContributionStore(), items ?? new StubItemStore([]), new StubAlbumSasMinter());

    private static AlbumItem Item(Guid albumId, int sortOrder, string contentType = "image/png") => new()
    {
        Id = Guid.NewGuid(),
        AlbumId = albumId,
        BlobRefId = Guid.NewGuid(),
        OriginalName = "x.png",
        ContentType = contentType,
        SortOrder = sortOrder,
        CreatedAtUtc = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc)
    };

    private static Task<ListMyAlbumsResult> Run(List<Album> rows, params AlbumItem[] items)
        => Handler(new StubStore(rows), items: new StubItemStore([.. items])).Handle(new ListMyAlbumsQuery(Owner, null, 25), CancellationToken.None);

    [Fact]
    public async Task NoChosenCover_RowCarriesFirstItemThumb()
    {
        var rows = Rows(1);
        var second = Item(rows[0].Id, 1);
        var first = Item(rows[0].Id, 0);

        var result = await Run(rows, second, first);

        Assert.Contains($"{rows[0].Id:N}/thumbs/{first.Id:N}", result.Items[0].CoverThumbUrl!.ToString());
    }

    [Fact]
    public async Task ChosenCover_RowCarriesThatItemThumb()
    {
        var rows = Rows(1);
        var first = Item(rows[0].Id, 0);
        var second = Item(rows[0].Id, 1);
        rows[0].CoverBlobRefId = second.BlobRefId;

        var result = await Run(rows, first, second);

        Assert.Contains($"{rows[0].Id:N}/thumbs/{second.Id:N}", result.Items[0].CoverThumbUrl!.ToString());
    }

    [Fact]
    public async Task ChosenCoverGone_FallsBackToFirstItem()
    {
        var rows = Rows(1);
        var first = Item(rows[0].Id, 0);
        var second = Item(rows[0].Id, 1);
        rows[0].CoverBlobRefId = Guid.NewGuid();

        var result = await Run(rows, second, first);

        Assert.Contains($"{rows[0].Id:N}/thumbs/{first.Id:N}", result.Items[0].CoverThumbUrl!.ToString());
    }

    [Fact]
    public async Task EmptyAlbum_CoverThumbUrlNull()
    {
        var result = await Run(Rows(1));

        Assert.Null(result.Items[0].CoverThumbUrl);
    }

    [Fact]
    public async Task NonImageCover_CoverThumbUrlNull()
    {
        var rows = Rows(1);

        var result = await Run(rows, Item(rows[0].Id, 0, "application/pdf"));

        Assert.Null(result.Items[0].CoverThumbUrl);
    }

    [Fact]
    public async Task Covers_ReadOncePerPage()
    {
        var rows = Rows(3);
        var items = new StubItemStore([.. rows.Select(r => Item(r.Id, 0))]);

        await Handler(new StubStore(rows), items: items).Handle(new ListMyAlbumsQuery(Owner, null, 25), CancellationToken.None);

        Assert.Equal(1, items.Calls);
    }

    private static List<Album> Rows(int n) => Enumerable.Range(0, n)
        .Select(i => new Album { Id = Guid.NewGuid(), OwnerAppUserId = Owner, Title = $"A{i}", LinkId = "abcdefg" + i, CreatedAtUtc = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc).AddMinutes(-i) })
        .ToList();

    private sealed class StubStore(List<Album> rows) : IAlbumStore
    {
        public int LastTake { get; private set; }
        public DateTime? AfterUtc { get; private set; }
        public Guid? AfterId { get; private set; }

        public Task<List<Album>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct)
        {
            LastTake = take;
            AfterUtc = afterUtc;
            AfterId = afterIdExcluded;
            return Task.FromResult(rows);
        }

        public Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
        public Task AddAsync(Album album, CancellationToken ct) => throw new NotSupportedException();
        public Task<Album?> FindByLinkIdAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
    }
}
