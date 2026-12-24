using System.Text;
using Microsoft.Extensions.Logging;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-036-03 (AC-036-3, TA-9.6): the anonymous album item download URL.</summary>
public class GetAlbumItemUrlHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
    private static readonly UnlockTokenService Tokens = new(Encoding.UTF8.GetBytes("unit-test-key"), () => Now);

    private readonly Recorder _logger = new();
    private readonly StubAlbumSasMinter _minter = new();
    private readonly Album _album = new()
    {
        Id = Guid.NewGuid(),
        Title = "Holiday",
        Status = AlbumStatus.Active,
        LinkId = wa.domain.ValueObjects.LinkId.Mint().Value
    };

    private readonly List<AlbumItem> _items = [];

    private AlbumItem Add(string type = "image/jpeg", string name = "f.jpg", Guid? albumId = null)
    {
        var item = new AlbumItem
        {
            Id = Guid.NewGuid(),
            AlbumId = albumId ?? _album.Id,
            BlobRefId = Guid.NewGuid(),
            OriginalName = name,
            SortOrder = _items.Count,
            ContentType = type,
            SizeBytes = 10
        };
        _items.Add(item);
        return item;
    }

    private (GetAlbumItemUrlHandler Handler, StubItemStore Items) Make()
    {
        var source = new StubContributionStore();
        source.Albums.Add(_album);
        var items = new StubItemStore(_items);
        return (new GetAlbumItemUrlHandler(new StubAlbumStore(source), items, Tokens, _minter, new WaTelemetryReporter(_logger, new byte[32]), new ManualTimeProvider(Now)), items);
    }

    [Fact]
    public async Task Malformed_Or_Unknown_Link_Null_NoItemRead()
    {
        var item = Add();
        var (handler, items) = Make();

        Assert.Null(await handler.Handle(new("short", item.Id.ToString("n"), null), CancellationToken.None));
        Assert.Null(await handler.Handle(new(wa.domain.ValueObjects.LinkId.Mint().Value, item.Id.ToString("n"), null), CancellationToken.None));
        Assert.Equal(0, items.Calls);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("foreign")]
    public async Task Malformed_Empty_Or_ForeignItemId_Null(string itemId)
    {
        var foreign = Add(albumId: Guid.NewGuid());
        var (handler, _) = Make();
        var id = itemId == "foreign" ? foreign.Id.ToString("n") : itemId;

        Assert.Null(await handler.Handle(new(_album.LinkId, id, null), CancellationToken.None));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task PasswordAlbum_NoToken_Gated_NoMint_NoTelemetry()
    {
        _album.PasswordHash = "hash";
        var item = Add();
        var (handler, items) = Make();

        var r = await handler.Handle(new(_album.LinkId, item.Id.ToString("n"), null), CancellationToken.None);

        Assert.True(r!.Gated);
        Assert.Null(r.Url);
        Assert.Equal(0, items.Calls);
        Assert.Null(_minter.LastDisposition);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task PasswordAlbum_ValidToken_Url()
    {
        _album.PasswordHash = "hash";
        var item = Add();
        var (handler, _) = Make();

        var r = await handler.Handle(new(_album.LinkId, item.Id.ToString("n"), Tokens.Mint(AlbumUnlockSubject.For(_album.Id))), CancellationToken.None);

        Assert.False(r!.Gated);
        Assert.NotNull(r.Url);
    }

    [Fact]
    public async Task Image_AttachmentDispositionWithEscapedName_ExpiresIn30Min()
    {
        var item = Add(name: "Q4 (final).jpg");
        var (handler, _) = Make();

        var r = await handler.Handle(new(_album.LinkId, item.Id.ToString("n"), null), CancellationToken.None);

        Assert.False(r!.Gated);
        Assert.Equal($"https://blob.test/albums/{_album.Id:N}/files/{item.Id:N}?sig=x", r.Url!.ToString());
        Assert.Equal("attachment;filename*=UTF-8''Q4%20%28final%29.jpg", _minter.LastDisposition);
        Assert.Equal(Now.AddMinutes(30), r.ExpiresAt);
    }

    [Fact]
    public async Task Video_EmitsIsVideoTrue_Image_False()
    {
        var video = Add("Video/MP4", "a.mp4");
        var image = Add("image/png", "b.png");
        var (handler, _) = Make();

        await handler.Handle(new(_album.LinkId, video.Id.ToString("n"), null), CancellationToken.None);
        await handler.Handle(new(_album.LinkId, image.Id.ToString("n"), null), CancellationToken.None);

        Assert.Equal([$"album_item_viewed {_album.Id:n} True", $"album_item_viewed {_album.Id:n} False"], _logger.Entries);
    }

    [Fact]
    public async Task Download_EmitsAlbumDownloadWithNormalizedPlatform_NotItemViewed()
    {
        var item = Add("image/png", "a.png");
        var (handler, _) = Make();
        var id = item.Id.ToString("n");

        var r = await handler.Handle(new(_album.LinkId, id, null, "iOS"), CancellationToken.None);
        await handler.Handle(new(_album.LinkId, id, null, "android"), CancellationToken.None);
        await handler.Handle(new(_album.LinkId, id, null, "Windows"), CancellationToken.None);

        Assert.Equal([$"album_download {_album.Id:n} ios", $"album_download {_album.Id:n} android", $"album_download {_album.Id:n} other"], _logger.Entries);
        Assert.StartsWith("attachment;", _minter.LastDisposition);
        Assert.Equal(Now.AddMinutes(30), r!.ExpiresAt);
    }

    [Fact]
    public async Task PasswordAlbum_NoToken_DownloadTap_Gated_NoTelemetry()
    {
        _album.PasswordHash = "hash";
        var item = Add();
        var (handler, _) = Make();

        var r = await handler.Handle(new(_album.LinkId, item.Id.ToString("n"), null, "ios"), CancellationToken.None);

        Assert.True(r!.Gated);
        Assert.Empty(_logger.Entries);
    }

    private sealed class Recorder : ILogger<WaTelemetryReporter>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add(formatter(state, exception));
    }
}
