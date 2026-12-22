using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-036-01: the contribute page state (AC-036-5, EC-036-4).</summary>
public class GetContributeStateHandlerTests
{
    private readonly AlbumWorld _w = new();

    private Task<GetContributeStateResult> Get(string? token, string? link = null) =>
        new GetContributeStateHandler(_w.Store, new StubAlbumStore(_w.Store), _w.Tokens, _w.Limits, _w.Time)
            .Handle(new GetContributeStateQuery(link ?? _w.Album.LinkId, token), CancellationToken.None);

    private async Task<AlbumContributionReason> Refused(string? token, string? link = null) =>
        (await Assert.ThrowsAsync<AlbumContributionException>(() => Get(token, link))).Reason;

    [Fact]
    public async Task LiveLink_ReturnsNameAndLimits_AlsoWhenClosed()
    {
        _w.Row.Name = "Maria";
        _w.Album.Status = AlbumStatus.Closed;

        var r = await Get(_w.Link);

        Assert.Equal((_w.Album.Id, "Summer", AlbumStatus.Closed, "Maria"), (r.AlbumId, r.Title, r.Status, r.ContributorName));
    }

    [Fact]
    public async Task Revoked_Or_Expired_LinkUpdated()
    {
        _w.Row.RevokedAtUtc = AlbumWorld.Now.UtcDateTime;
        Assert.Equal(AlbumContributionReason.LinkUpdated, await Refused(_w.Link));

        _w.Row.RevokedAtUtc = null;
        _w.Time.Now = AlbumWorld.Now.AddDays(30);
        Assert.Equal(AlbumContributionReason.LinkUpdated, await Refused(_w.Link));
    }

    [Fact]
    public async Task BadSignature_UnknownLink_OrOtherAlbum_NotFound()
    {
        Assert.Equal(AlbumContributionReason.NotFound, await Refused("x"));
        Assert.Equal(AlbumContributionReason.NotFound, await Refused(_w.Link, "zzzz2345"));
        _w.Row.AlbumId = Guid.NewGuid();
        Assert.Equal(AlbumContributionReason.NotFound, await Refused(_w.Link));
    }
}
