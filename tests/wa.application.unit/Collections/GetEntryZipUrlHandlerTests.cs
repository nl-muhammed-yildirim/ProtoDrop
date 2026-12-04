using Azure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>US-027-02 (FR-027-2, AC-027-2, EC-027-1): owner, cap, cache-hit and generate hand-off of the per-entry zip.</summary>
public class GetEntryZipUrlHandlerTests
{
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid CollectionId = Guid.NewGuid();
    private static readonly Guid EntryId = Guid.NewGuid();

    private static PublicFileItem File(string name, long size) => new(Guid.NewGuid(), name, size);

    private static EntryZipSource Source(Guid? owner = null, string? plan = "pro", params PublicFileItem[] files)
        => new(owner ?? Owner, plan, files.Length == 0 ? [File("a.pdf", 10)] : files);

    private static (GetEntryZipUrlHandler Handler, StubSource Src, StubLimits Limits, StubBlobs Blobs, StubMinter Minter) Build(
        EntryZipSource? source, long cap = 1000, bool exists = false, bool throw503 = false)
    {
        var src = new StubSource(source);
        var limits = new StubLimits(cap);
        var blobs = new StubBlobs(exists, throw503);
        var minter = new StubMinter();
        var handler = new GetEntryZipUrlHandler(src, limits, blobs, minter, new ConfigurationBuilder().Build(), NullLogger<GetEntryZipUrlHandler>.Instance);
        return (handler, src, limits, blobs, minter);
    }

    private static Task<EntryZipResult> Run(GetEntryZipUrlHandler h) => h.Handle(new GetEntryZipUrlQuery(Owner, CollectionId, EntryId), CancellationToken.None);

    [Fact]
    public async Task ZipExists_ReturnsOkWithMintedUrl_ForThatEntry()
    {
        var (h, _, _, blobs, minter) = Build(Source(), exists: true);

        var r = await Run(h);

        Assert.Equal(EntryZipState.Ok, r.State);
        Assert.Equal(minter.Url, r.Url);
        Assert.Equal((CollectionId, EntryId), minter.Minted.Single());
        Assert.Equal(BlobPaths.CollectionEntryZip(CollectionId, EntryId), blobs.ExistsPaths.Single());
    }

    [Fact]
    public async Task ZipMissing_ReturnsGenerating2_NoMint()
    {
        var (h, _, _, _, minter) = Build(Source(), exists: false);

        var r = await Run(h);

        Assert.Equal(EntryZipState.Generating, r.State);
        Assert.Equal(2, r.PollAfterSec);
        Assert.Null(r.Url);
        Assert.Empty(minter.Minted);
    }

    [Fact]
    public async Task ForeignOwner_NotFound_NoBlobCall()
    {
        var (h, _, _, blobs, _) = Build(Source(owner: Guid.NewGuid()));

        var r = await Run(h);

        Assert.Equal(EntryZipState.NotFound, r.State);
        Assert.Empty(blobs.ExistsPaths);
    }

    [Fact]
    public async Task UnknownEntry_NotFound()
    {
        var (h, _, _, blobs, _) = Build(null);

        var r = await Run(h);

        Assert.Equal(EntryZipState.NotFound, r.State);
        Assert.Empty(blobs.ExistsPaths);
    }

    [Fact]
    public async Task ZeroFiles_NotFound()
    {
        var (h, _, _, _, _) = Build(new EntryZipSource(Owner, "pro", []));

        var r = await Run(h);

        Assert.Equal(EntryZipState.NotFound, r.State);
    }

    [Fact]
    public async Task SingleFile_IsZippable()
    {
        var (h, _, _, _, _) = Build(Source(files: File("empty.txt", 0)));

        var r = await Run(h);

        Assert.Equal(EntryZipState.Generating, r.State);
    }

    [Fact]
    public async Task OverOwnerPlanCap_TooLarge_NoBlobCall()
    {
        var (h, _, limits, blobs, _) = Build(Source(plan: "pro", files: [File("a", 600), File("b", 401)]), cap: 1000);

        var r = await Run(h);

        Assert.Equal(EntryZipState.TooLarge, r.State);
        Assert.Equal("pro", limits.Asked.Single());
        Assert.Empty(blobs.ExistsPaths);
    }

    [Fact]
    public async Task NullPlanCode_ResolvesGuestPlan()
    {
        var (h, _, limits, _, _) = Build(new EntryZipSource(Owner, null, [File("a", 1)]));

        await Run(h);

        Assert.Equal(ILimitsProvider.GuestPlanCode, limits.Asked.Single());
    }

    [Fact]
    public async Task AtCapExactly_IsAllowed()
    {
        var (h, _, _, _, _) = Build(Source(files: [File("a", 600), File("b", 400)]), cap: 1000);

        var r = await Run(h);

        Assert.Equal(EntryZipState.Generating, r.State);
    }

    [Fact]
    public async Task Blob503_StorageUnavailable()
    {
        var (h, _, _, _, _) = Build(Source(), throw503: true);

        var r = await Run(h);

        Assert.Equal(EntryZipState.StorageUnavailable, r.State);
    }

    private sealed class StubSource(EntryZipSource? source) : ICollectionEntryZipSource
    {
        public Task<EntryZipSource?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct) => Task.FromResult(source);
    }

    private sealed class StubLimits(long cap) : ILimitsProvider
    {
        public List<string?> Asked { get; } = [];

        public Task<LimitsRecord> Resolve(string? planCode, CancellationToken cancellationToken = default)
        {
            Asked.Add(planCode);
            return Task.FromResult(new LimitsRecord { MaxZipSize = cap });
        }
    }

    private sealed class StubBlobs(bool exists, bool throw503) : IBlobStore
    {
        public List<string> ExistsPaths { get; } = [];

        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
        {
            ExistsPaths.Add(path);
            if (throw503) throw new RequestFailedException(503, "down");
            return Task.FromResult(exists);
        }

        public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubMinter : ICollectionZipSasMinter
    {
        public Uri Url { get; } = new("https://blob.example/zip?sig=x");
        public List<(Guid, Guid)> Minted { get; } = [];

        public Uri MintCollectionEntryZip(Guid collectionId, Guid entryId)
        {
            Minted.Add((collectionId, entryId));
            return Url;
        }
    }
}
