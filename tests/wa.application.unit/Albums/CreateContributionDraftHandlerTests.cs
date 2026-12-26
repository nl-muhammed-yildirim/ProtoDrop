using wa.application.Limits;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-036-01 (TA-4.2 #42): the contribution draft.</summary>
public class CreateContributionDraftHandlerTests
{
    private const long Mb = 1024 * 1024;
    private readonly AlbumWorld _w = new();

    private Task<ContributionDraftResult> Draft(string? token, Guid? user, params long[] sizes) =>
        new CreateContributionDraftHandler(_w.Store, _w.Tokens, _w.Limits, _w.Usage, new StubMinter(), _w.Time).Handle(
            new CreateContributionDraftCommand(_w.Album.Id, token, user, sizes.Select((s, i) => new CreateDraftFile { Name = $"f{i}", SizeBytes = s, ContentType = "text/plain" }).ToList()),
            CancellationToken.None);

    [Fact]
    public async Task Token_OrOwner_MintsOneUrlPerFile()
    {
        Assert.Equal(2, (await Draft(_w.Link, null, 1, 2)).Files.Count);
        Assert.Single((await Draft(null, _w.Album.OwnerAppUserId, 1)).Files);
    }

    [Fact]
    public async Task Draft_MintsDistinctThumbSlotPerFile_AndThumbMaxBytes()
    {
        var r = await Draft(_w.Link, null, 1, 2);

        Assert.Equal(AlbumItem.ThumbMaxBytes, r.ThumbMaxBytes);
        Assert.All(r.Files, f =>
        {
            Assert.NotEqual(f.FileId, f.ThumbFileId);
            Assert.Contains($"/staging/{r.DraftId:N}/f/{f.ThumbFileId:N}", f.ThumbUploadUrl.AbsolutePath, StringComparison.Ordinal);
        });
        Assert.Equal(4, r.Files.Select(f => f.FileId).Concat(r.Files.Select(f => f.ThumbFileId)).Distinct().Count());
    }

    [Fact]
    public async Task NeitherTokenNorSession_Unauthenticated()
    {
        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Draft(null, null, 1));

        Assert.Equal(AlbumContributionReason.Unauthenticated, ex.Reason);
    }

    [Fact]
    public async Task ClosedAlbum_ContributorRefused_OwnerAllowed()
    {
        _w.Album.Status = AlbumStatus.Closed;

        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Draft(_w.Link, null, 1));

        Assert.Equal(AlbumContributionReason.Closed, ex.Reason);
        Assert.Single((await Draft(null, _w.Album.OwnerAppUserId, 1)).Files);
    }

    [Fact]
    public async Task PlanQuota_CheckedBeforeAlbumCap()
    {
        _w.Album.MaxSizeBytes = 1;
        _w.Limits.Limits = new LimitsRecord { MaxTransferSize = Mb, MaxSingleFile = Mb, StorageQuota = 10 };

        await Assert.ThrowsAsync<StorageQuotaExceededException>(() => Draft(_w.Link, null, 11));
    }

    [Fact]
    public async Task AC034_4_TwoGbCap_NineteenTenthsUsed_200Mb_RejectedNamesCap()
    {
        const long Gb = 1024 * Mb;
        _w.Album.MaxSizeBytes = 2 * Gb;
        _w.Store.Totals[_w.Album.Id] = new AlbumTotals(1, 19 * Gb / 10);

        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Draft(_w.Link, null, 200 * Mb));

        Assert.Equal(AlbumContributionReason.Full, ex.Reason);
        Assert.Contains("2 GB", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OverCap_NamesCap_ExactlyAtCapPasses_NullCapUnlimited()
    {
        _w.Album.MaxSizeBytes = 10 * Mb;
        _w.Store.Totals[_w.Album.Id] = new AlbumTotals(1, 4 * Mb);

        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Draft(_w.Link, null, (6 * Mb) + 1));

        Assert.Equal(AlbumContributionReason.Full, ex.Reason);
        Assert.Contains("10 MB", ex.Message, StringComparison.Ordinal);
        Assert.Single((await Draft(_w.Link, null, 6 * Mb)).Files);
        _w.Album.MaxSizeBytes = null;
        Assert.Single((await Draft(_w.Link, null, 100 * Mb)).Files);
    }
}
