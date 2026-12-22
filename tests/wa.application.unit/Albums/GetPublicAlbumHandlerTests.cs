using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-034-01 (AC-034-1): the anonymous album read returns title and status, nothing else.</summary>
public class GetPublicAlbumHandlerTests
{
    [Theory]
    [InlineData("short")]
    [InlineData("")]
    [InlineData("UPPERCASE1")]
    public async Task MalformedLink_Null_NoStoreCall(string linkId)
    {
        var store = new StubStore(null);

        var result = await new GetPublicAlbumHandler(store).Handle(new GetPublicAlbumQuery(linkId), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task UnknownLink_Null()
    {
        var store = new StubStore(null);

        var result = await new GetPublicAlbumHandler(store).Handle(new GetPublicAlbumQuery(wa.domain.ValueObjects.LinkId.Mint().Value), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(1, store.Calls);
    }

    [Fact]
    public async Task Found_ReturnsTitleAndStatus()
    {
        var album = new Album { Id = Guid.NewGuid(), Title = "Holiday", Status = AlbumStatus.Active, LinkId = wa.domain.ValueObjects.LinkId.Mint().Value };

        var result = await new GetPublicAlbumHandler(new StubStore(album)).Handle(new GetPublicAlbumQuery(album.LinkId), CancellationToken.None);

        Assert.Equal(new GetPublicAlbumResult("Holiday", AlbumStatus.Active), result);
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
