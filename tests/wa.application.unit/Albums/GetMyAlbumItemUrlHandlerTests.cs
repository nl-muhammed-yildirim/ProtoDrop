using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>T-036-02-02 (AC1, AC4): the owner's read URL of one album item, without a password.</summary>
public class GetMyAlbumItemUrlHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);

    private readonly StubAlbumSasMinter _minter = new();
    private readonly Album _album = new()
    {
        Id = Guid.NewGuid(),
        OwnerAppUserId = Guid.NewGuid(),
        Title = "Holiday",
        Status = AlbumStatus.Active,
        LinkId = wa.domain.ValueObjects.LinkId.Mint().Value
    };

    private readonly List<AlbumItem> _items = [];

    private AlbumItem Add(Guid? albumId = null)
    {
        var item = new AlbumItem { Id = Guid.NewGuid(), AlbumId = albumId ?? _album.Id, BlobRefId = Guid.NewGuid(), OriginalName = "f.jpg", SortOrder = _items.Count, ContentType = "image/jpeg", SizeBytes = 10 };
        _items.Add(item);
        return item;
    }

    private GetMyAlbumItemUrlHandler Make()
    {
        var source = new StubContributionStore();
        source.Albums.Add(_album);
        return new GetMyAlbumItemUrlHandler(source, new StubItemStore(_items), _minter, new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, new byte[32]), new ManualTimeProvider(Now));
    }

    [Fact]
    public async Task Owner_PasswordAlbum_AttachmentUrl_ExpiresIn30Min()
    {
        _album.PasswordHash = "hash";
        var item = Add();

        var r = await Make().Handle(new GetMyAlbumItemUrlQuery(_album.OwnerAppUserId, _album.Id, item.Id.ToString("n")), CancellationToken.None);

        Assert.False(r!.Gated);
        Assert.Equal($"https://blob.test/albums/{_album.Id:N}/files/{item.Id:N}?sig=x", r.Url!.ToString());
        Assert.Equal("attachment;filename*=UTF-8''f.jpg", _minter.LastDisposition);
        Assert.Equal(Now.AddMinutes(30), r.ExpiresAt);
    }

    [Fact]
    public async Task ItemOfOtherAlbum_Null()
    {
        var foreign = Add(Guid.NewGuid());

        Assert.Null(await Make().Handle(new GetMyAlbumItemUrlQuery(_album.OwnerAppUserId, _album.Id, foreign.Id.ToString("n")), CancellationToken.None));
    }

    [Fact]
    public async Task NonOwner_NotFound()
    {
        var item = Add();

        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() =>
            Make().Handle(new GetMyAlbumItemUrlQuery(Guid.NewGuid(), _album.Id, item.Id.ToString("n")), CancellationToken.None));

        Assert.Equal(AlbumContributionReason.NotFound, ex.Reason);
        Assert.Null(_minter.LastDisposition);
    }
}
