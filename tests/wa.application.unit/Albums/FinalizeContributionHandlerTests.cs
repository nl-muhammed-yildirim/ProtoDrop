using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Blob;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-036-01 (TA-4.2 #43): the contribution finalize.</summary>
public class FinalizeContributionHandlerTests
{
    private readonly AlbumWorld _w = new();
    private readonly StubBlobs _blobs = new();
    private readonly StubContentWriter _writer = new();
    private readonly CapturingLogger<WaTelemetryReporter> _telemetry = new();
    private readonly Guid _draftId = Guid.NewGuid();

    private List<FinalizeFile> Files(long actual = 5)
    {
        var files = Enumerable.Range(0, 2)
            .Select(_ => new FinalizeFile { FileId = Guid.NewGuid(), Name = "same.txt", SizeBytes = 5, ContentType = "text/plain" })
            .ToList();
        foreach (var f in files) _blobs.Seed(_draftId, f, actual);
        return files;
    }

    private Task<FinalizeContributionResult> Finalize(string? token, string? name, List<FinalizeFile> files, Guid? user = null, IReadOnlyDictionary<Guid, Guid>? thumbs = null) =>
        new FinalizeContributionHandler(
                _w.Store, _w.Tokens, _w.Limits, _w.Usage, _blobs, _writer, _w.Events, new WaTelemetryReporter(_telemetry, [1, 2, 3]), _w.Time,
                NullLogger<FinalizeContributionHandler>.Instance)
            .Handle(new FinalizeContributionCommand(_w.Album.Id, _draftId, token, user, name, files, thumbs), CancellationToken.None);

    [Fact]
    public async Task Contributor_SavesItems_NewIds_OneEventEach_TokenIdNeverName()
    {
        var files = Files();

        var result = await Finalize(_w.Link, "  Maria ", files);

        var saved = Assert.Single(_w.Store.Saved);
        Assert.Equal(("Maria", (Guid?)_w.Row.Id), (saved.ContributorName, saved.ContributorTokenId));
        Assert.Equal(result.ItemIds, saved.Items.Select(i => i.Id));
        Assert.Empty(result.ItemIds.Intersect(files.Select(f => f.FileId)));
        Assert.All(saved.Items, i => Assert.Equal(("same.txt", "Maria"), (i.OriginalName, i.ContributorName)));
        Assert.Equal(2, _w.Events.Published.Count);
        Assert.All(_w.Events.Published, e =>
        {
            Assert.Equal(EventType.AlbumItemAdded, e.Type);
            var json = JsonSerializer.Serialize(e.Payload);
            Assert.Contains(_w.Row.Id.ToString(), json, StringComparison.Ordinal);
            Assert.DoesNotContain("Maria", json, StringComparison.Ordinal);
        });
        Assert.NotEmpty(_telemetry.Entries);
        Assert.Empty(_blobs.Deleted);
    }

    [Fact]
    public async Task Owner_HasNoName()
    {
        await Finalize(null, "ignored", Files(), _w.Album.OwnerAppUserId);

        var saved = Assert.Single(_w.Store.Saved);
        Assert.Null(saved.ContributorTokenId);
        Assert.All(saved.Items, i => Assert.Null(i.ContributorName));
    }

    [Fact]
    public async Task BlankName_Null_TooLongName_FieldContributorName()
    {
        await Finalize(_w.Link, "   ", Files());
        Assert.Null(Assert.Single(_w.Store.Saved).ContributorName);

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Finalize(_w.Link, new string('x', 101), Files()));
        Assert.Equal("contributorName", ex.Field);
    }

    [Theory]
    [InlineData(AlbumSaveOutcome.NotFound, AlbumContributionReason.NotFound)]
    [InlineData(AlbumSaveOutcome.LinkUpdated, AlbumContributionReason.LinkUpdated)]
    [InlineData(AlbumSaveOutcome.Closed, AlbumContributionReason.Closed)]
    [InlineData(AlbumSaveOutcome.Full, AlbumContributionReason.Full)]
    public async Task NotSaved_CopiesDeleted(AlbumSaveOutcome outcome, AlbumContributionReason reason)
    {
        _w.Store.SaveOutcome = outcome;

        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Finalize(_w.Link, null, Files()));

        Assert.Equal(reason, ex.Reason);
        Assert.Equal(_blobs.Copied, _blobs.Deleted);
        Assert.Empty(_w.Events.Published);
        Assert.Empty(_telemetry.Entries);
    }

    [Fact]
    public async Task StorageFullOnSave_ThrowsQuotaNotCap_CopiesDeleted()
    {
        var files = Files();
        _w.Store.SaveOutcome = AlbumSaveOutcome.StorageFull;

        await Assert.ThrowsAsync<StorageQuotaExceededException>(() => Finalize(_w.Link, null, files));

        Assert.Equal(_blobs.Copied, _blobs.Deleted);
        Assert.Empty(_w.Events.Published);
        Assert.Empty(_telemetry.Entries);
    }

    [Fact]
    public async Task Save_CarriesOwnerStorageQuota()
    {
        await Finalize(_w.Link, null, Files());

        Assert.Equal(_w.Limits.Limits.StorageQuota, Assert.Single(_w.Store.Saved).StorageQuota);
    }

    [Fact]
    public async Task SizeMismatch_CopiesDeleted()
    {
        await Assert.ThrowsAsync<BlobSizeMismatchException>(() => Finalize(_w.Link, null, Files(actual: 6)));

        Assert.NotEmpty(_blobs.Deleted);
        Assert.Equal(_blobs.Copied, _blobs.Deleted);
        Assert.Empty(_w.Store.Saved);
    }

    [Fact]
    public async Task ThrownSave_CopiesDeleted()
    {
        _w.Store.ThrowOnSave = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Finalize(_w.Link, null, Files()));

        Assert.Equal(2, _blobs.Deleted.Count);
        Assert.Empty(_telemetry.Entries);
    }

    [Fact]
    public async Task NoFiles_Refused()
    {
        await Assert.ThrowsAsync<AlbumValidationException>(() => Finalize(_w.Link, null, []));
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private (List<FinalizeFile> Files, Guid Thumb, Dictionary<Guid, Guid> Map) WithThumb(byte[]? staged)
    {
        var files = Files();
        var thumb = Guid.NewGuid();
        if (staged is not null) _blobs.SeedContent(_draftId, thumb, staged);
        return (files, thumb, new Dictionary<Guid, Guid> { [files[0].FileId] = thumb });
    }

    [Fact]
    public async Task Thumb_ValidPng_WrittenWithSniffedType_UnderItemPath()
    {
        var (files, _, map) = WithThumb(Png);

        var result = await Finalize(_w.Link, null, files, thumbs: map);

        var written = Assert.Single(_writer.Written);
        Assert.Equal(BlobPaths.AlbumThumb(_w.Album.Id, result.ItemIds[0]), written.Path);
        Assert.Equal("image/png", written.ContentType);
        Assert.Equal(Png, written.Bytes);
        Assert.Equal(2, _w.Store.Saved.Single().Blobs.Count); // the thumbnail is no BlobRef: no cap or quota effect
    }

    [Fact]
    public async Task Thumb_OverMaxBytes_Skipped_OriginalSaved()
    {
        var big = new byte[AlbumItem.ThumbMaxBytes + 1];
        Png.CopyTo(big, 0);
        var (files, _, map) = WithThumb(big);

        var result = await Finalize(_w.Link, null, files, thumbs: map);

        Assert.Empty(_writer.Written);
        Assert.Equal(2, result.ItemIds.Count);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("<html><body>hi</body></html>")]
    public async Task Thumb_SvgOrHtml_Skipped_ClientTypeIgnored(string content)
    {
        var (files, _, map) = WithThumb(System.Text.Encoding.UTF8.GetBytes(content));

        await Finalize(_w.Link, null, files, thumbs: map);

        Assert.Empty(_writer.Written);
        Assert.Single(_w.Store.Saved);
    }

    [Fact]
    public async Task Thumb_Missing_Skipped_OriginalSaved()
    {
        var (files, _, map) = WithThumb(null);

        var result = await Finalize(_w.Link, null, files, thumbs: map);

        Assert.Empty(_writer.Written);
        Assert.Equal(2, result.ItemIds.Count);
    }

    [Fact]
    public async Task Thumb_SaveRefused_ThumbDeletedWithOriginals()
    {
        _w.Store.SaveOutcome = AlbumSaveOutcome.Closed;
        var (files, _, map) = WithThumb(Png);

        await Assert.ThrowsAsync<AlbumContributionException>(() => Finalize(_w.Link, null, files, thumbs: map));

        var thumbPath = Assert.Single(_writer.Written).Path;
        Assert.Contains(thumbPath, _blobs.Deleted);
        Assert.All(_blobs.Copied, c => Assert.Contains(c, _blobs.Deleted));
    }
}
