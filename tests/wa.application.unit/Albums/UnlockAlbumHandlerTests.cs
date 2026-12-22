using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-034-02: the album unlock check, its token binding and its failure telemetry.</summary>
public class UnlockAlbumHandlerTests
{
    private const string Password = "s3cret-pass";

    private readonly UnlockTokenService _tokens = new(Encoding.UTF8.GetBytes("unit-test-key"), () => new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero));
    private readonly Recorder _logger = new();
    private readonly Album _album = NewAlbum(Password);

    private static Album NewAlbum(string? password)
    {
        var id = Guid.NewGuid();
        return new Album
        {
            Id = id,
            Title = "Holiday",
            Status = AlbumStatus.Active,
            LinkId = wa.domain.ValueObjects.LinkId.Mint().Value,
            PasswordHash = password is null ? null : new PasswordHasher<string>().HashPassword(id.ToString("n"), password)
        };
    }

    private Task<UnlockAlbumResult> Run(StubStore store, string linkId, string? password) =>
        new UnlockAlbumHandler(store, _tokens, new WaTelemetryReporter(_logger, Encoding.UTF8.GetBytes("unit-test-key")))
            .Handle(new UnlockAlbumCommand(linkId, password), CancellationToken.None);

    [Fact]
    public async Task RightPassword_MintsAlbumBoundToken_NoFailureEvent()
    {
        var result = await Run(new StubStore(_album), _album.LinkId, Password);

        Assert.Equal(AlbumUnlockState.Unlocked, result.State);
        Assert.True(_tokens.Verify(result.Token, AlbumUnlockSubject.For(_album.Id)));
        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData("wrong-pass")]
    [InlineData("S3CRET-PASS")] // the check is case-sensitive, like transfers
    public async Task WrongPassword_NoToken_OneFailureEventWithoutThePassword(string attempt)
    {
        var result = await Run(new StubStore(_album), _album.LinkId, attempt);

        Assert.Equal(AlbumUnlockState.WrongPassword, result.State);
        Assert.Null(result.Token);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal($"album_unlock_failed {_album.Id:n}", entry);
        Assert.DoesNotContain(attempt, entry);
    }

    [Fact]
    public async Task NullPassword_Validation_NoStoreCall()
    {
        var store = new StubStore(_album);

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Run(store, _album.LinkId, null));

        Assert.Equal("password", ex.Field);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task MalformedLink_NotFound_NoStoreCall()
    {
        var store = new StubStore(_album);

        var result = await Run(store, "NOPE", Password);

        Assert.Equal(AlbumUnlockState.NotFound, result.State);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task UnknownLink_NotFound()
    {
        var result = await Run(new StubStore(null), "abcd2345", Password);

        Assert.Equal(AlbumUnlockState.NotFound, result.State);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task AlbumWithoutPassword_NotFound_NoEvent()
    {
        var open = NewAlbum(null);

        var result = await Run(new StubStore(open), open.LinkId, Password);

        Assert.Equal(AlbumUnlockState.NotFound, result.State);
        Assert.Empty(_logger.Entries);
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

    private sealed class Recorder : ILogger<WaTelemetryReporter>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add(formatter(state, exception));
    }
}
