using System.Text;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Transfers;

namespace wa.application.unit.Albums;

/// <summary>US-034-02: an unlock token is bound to one album and never crosses to another album or to a transfer.</summary>
public class AlbumUnlockSubjectTests
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("unit-test-key");
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);

    private readonly UnlockTokenService _tokens = new(Key, () => Now);

    [Fact]
    public void AlbumToken_OpensOnlyItsOwnAlbum()
    {
        var a = Guid.NewGuid();
        var token = _tokens.Mint(AlbumUnlockSubject.For(a));

        Assert.True(_tokens.Verify(token, AlbumUnlockSubject.For(a)));
        Assert.False(_tokens.Verify(token, AlbumUnlockSubject.For(Guid.NewGuid())));
    }

    [Fact]
    public void AlbumAndTransferTokens_NeverCross_EvenWithASharedLinkId()
    {
        const string linkId = "abcd2345"; // the album and the transfer may share this text
        var albumId = Guid.NewGuid();

        Assert.False(_tokens.Verify(_tokens.Mint(AlbumUnlockSubject.For(albumId)), linkId));
        Assert.False(_tokens.Verify(_tokens.Mint(linkId), AlbumUnlockSubject.For(albumId)));
    }

    [Fact]
    public void AlbumToken_ExpiresAfterSevenDays()
    {
        var subject = AlbumUnlockSubject.For(Guid.NewGuid());
        var token = _tokens.Mint(subject);

        var later = new UnlockTokenService(Key, () => Now.AddDays(UnlockTokenService.LifetimeDays));

        Assert.False(later.Verify(token, subject));
    }
}
