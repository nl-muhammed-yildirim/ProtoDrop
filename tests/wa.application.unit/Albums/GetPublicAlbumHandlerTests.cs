using System.Text;
using Microsoft.Extensions.Logging;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-034-01 (AC-034-1): the anonymous album read returns title, status and the gate flag; a password album is gated (US-034-02).</summary>
public class GetPublicAlbumHandlerTests
{
    private static readonly UnlockTokenService Tokens = new(Encoding.UTF8.GetBytes("unit-test-key"), () => new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero));

    private readonly Recorder _logger = new();

    private GetPublicAlbumHandler Handler(IAlbumStore store) => new(store, Tokens, new WaTelemetryReporter(_logger, new byte[32]));

    private static Album NewAlbum(string? passwordHash = null) =>
        new() { Id = Guid.NewGuid(), Title = "Holiday", Status = AlbumStatus.Active, LinkId = wa.domain.ValueObjects.LinkId.Mint().Value, PasswordHash = passwordHash };

    [Theory]
    [InlineData("short")]
    [InlineData("")]
    [InlineData("UPPERCASE1")]
    public async Task MalformedLink_Null_NoStoreCall(string linkId)
    {
        var store = new StubStore(null);

        var result = await Handler(store).Handle(new GetPublicAlbumQuery(linkId), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task UnknownLink_Null()
    {
        var store = new StubStore(null);

        var result = await Handler(store).Handle(new GetPublicAlbumQuery(wa.domain.ValueObjects.LinkId.Mint().Value), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(1, store.Calls);
    }

    [Fact]
    public async Task Found_ReturnsTitleAndStatus()
    {
        var album = NewAlbum();

        var result = await Handler(new StubStore(album)).Handle(new GetPublicAlbumQuery(album.LinkId), CancellationToken.None);

        Assert.Equal(new GetPublicAlbumResult("Holiday", AlbumStatus.Active, false), result);
    }

    [Fact]
    public async Task PasswordAlbum_NoToken_Gated_TitleWithheld() // AC-034-2
    {
        var album = NewAlbum("hash");

        var result = await Handler(new StubStore(album)).Handle(new GetPublicAlbumQuery(album.LinkId), CancellationToken.None);

        Assert.Equal(new GetPublicAlbumResult(null, AlbumStatus.Active, true), result);
    }

    [Fact]
    public async Task PasswordAlbum_ValidToken_Open()
    {
        var album = NewAlbum("hash");
        var token = Tokens.Mint(AlbumUnlockSubject.For(album.Id));

        var result = await Handler(new StubStore(album)).Handle(new GetPublicAlbumQuery(album.LinkId, token), CancellationToken.None);

        Assert.Equal(new GetPublicAlbumResult("Holiday", AlbumStatus.Active, false), result);
    }

    [Fact]
    public async Task PasswordAlbum_OtherAlbumOrTransferToken_Gated()
    {
        var album = NewAlbum("hash");

        foreach (var token in new[] { Tokens.Mint(AlbumUnlockSubject.For(Guid.NewGuid())), Tokens.Mint(album.LinkId), "junk" })
        {
            var result = await Handler(new StubStore(album)).Handle(new GetPublicAlbumQuery(album.LinkId, token), CancellationToken.None);

            Assert.True(result!.PasswordRequired);
            Assert.Null(result.Title);
        }
    }

    [Fact]
    public async Task OpenAlbum_TokenIgnored()
    {
        var album = NewAlbum();

        var result = await Handler(new StubStore(album)).Handle(new GetPublicAlbumQuery(album.LinkId, "junk"), CancellationToken.None);

        Assert.Equal(new GetPublicAlbumResult("Holiday", AlbumStatus.Active, false), result);
    }

    [Fact]
    public async Task OpenAlbum_EmitsAlbumOpened_WithIsMobile() // US-037-01
    {
        var album = NewAlbum();
        var handler = Handler(new StubStore(album));

        await handler.Handle(new GetPublicAlbumQuery(album.LinkId, null, true), CancellationToken.None);
        await handler.Handle(new GetPublicAlbumQuery(album.LinkId, null, false), CancellationToken.None);

        Assert.Equal([$"album_opened {album.Id:n} True", $"album_opened {album.Id:n} False"], _logger.Entries);
    }

    [Fact]
    public async Task PasswordAlbum_ValidToken_EmitsAlbumOpened()
    {
        var album = NewAlbum("hash");
        var token = Tokens.Mint(AlbumUnlockSubject.For(album.Id));

        await Handler(new StubStore(album)).Handle(new GetPublicAlbumQuery(album.LinkId, token), CancellationToken.None);

        Assert.Equal([$"album_opened {album.Id:n} False"], _logger.Entries);
    }

    [Fact]
    public async Task Gated_Unknown_Malformed_EmitNothing()
    {
        var gated = NewAlbum("hash");

        await Handler(new StubStore(gated)).Handle(new GetPublicAlbumQuery(gated.LinkId, null, true), CancellationToken.None);
        await Handler(new StubStore(null)).Handle(new GetPublicAlbumQuery(wa.domain.ValueObjects.LinkId.Mint().Value, null, true), CancellationToken.None);
        await Handler(new StubStore(null)).Handle(new GetPublicAlbumQuery("short", null, true), CancellationToken.None);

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

    private sealed class StubStore(Album? album) : IAlbumStore
    {
        public int Calls { get; private set; }

        public Task<Album?> FindByLinkIdAsync(string linkId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(album);
        }

        public Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
        public Task AddAsync(Album a, CancellationToken ct) => throw new NotSupportedException();
        public Task<List<Album>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct) => throw new NotSupportedException();
    }
}
