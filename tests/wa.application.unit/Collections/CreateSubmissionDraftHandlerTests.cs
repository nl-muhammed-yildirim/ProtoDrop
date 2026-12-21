using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>US-026-01 (TA-4.2 #28): the draft step checks the owner's plan, refuses closed collections, accepts past-due ones and mints one SAS per file.</summary>
public class CreateSubmissionDraftHandlerTests
{
    private const long Gb = 1_073_741_824L;
    private const string Link = "abcd2345";

    [Fact]
    public async Task OwnerPlanLimits_Used_GuestSessionIrrelevant() // FR-026-4: 6 GB passes against a Pro-like owner (Free would refuse at 5 GB)
    {
        var f = new Fixture(Collection(), new LimitsRecord { MaxTransferSize = 10 * Gb, MaxSingleFile = 10 * Gb });

        var result = await f.Run(new CreateDraftFile { Name = "big.bin", SizeBytes = 6 * Gb });

        Assert.NotNull(result);
        Assert.Single(result.Files);
    }

    [Fact]
    public async Task TotalOverOwnerMax_Throws_AC026_3()
    {
        var f = new Fixture(Collection(), new LimitsRecord { MaxTransferSize = 10 * Gb, MaxSingleFile = 10 * Gb });

        var ex = await Assert.ThrowsAsync<TransferSizeExceededException>(() =>
            f.Run(new CreateDraftFile { Name = "a", SizeBytes = 6 * Gb }, new CreateDraftFile { Name = "b", SizeBytes = 4 * Gb + 1 }));

        Assert.Equal(10 * Gb + 1, ex.TotalBytes);
        Assert.Contains("10.0 GB", ex.Message);
    }

    [Fact]
    public async Task SingleFileOverOwnerMax_Throws()
    {
        var f = new Fixture(Collection(), new LimitsRecord { MaxTransferSize = 5000, MaxSingleFile = 1000 });

        var ex = await Assert.ThrowsAsync<TransferSizeExceededException>(() => f.Run(new CreateDraftFile { Name = "a", SizeBytes = 1001 }));

        Assert.Equal(1001, ex.SingleFileBytes);
        Assert.Equal(1000, ex.MaxSingleFile);
    }

    [Fact]
    public async Task ExactlyAtLimit_Passes()
    {
        var f = new Fixture(Collection(), new LimitsRecord { MaxTransferSize = 2000, MaxSingleFile = 1000 });

        var result = await f.Run(new CreateDraftFile { Name = "a", SizeBytes = 1000 }, new CreateDraftFile { Name = "b", SizeBytes = 1000 });

        Assert.NotNull(result);
        Assert.Equal(2, result.Files.Count);
    }

    [Fact]
    public async Task Closed_ThrowsCollectionClosed()
    {
        var f = new Fixture(Collection(CollectionStatus.Closed), new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000 });

        await Assert.ThrowsAsync<CollectionClosedException>(() => f.Run(new CreateDraftFile { Name = "a", SizeBytes = 1 }));
        Assert.Empty(f.Minter.Mints);
    }

    [Fact]
    public async Task FullCollection_Throws_NoUploadUrlMinted() // D-37
    {
        var f = new Fixture(Collection(), new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000 });
        f.Store.EntryCount = Collection_MaxEntries;

        await Assert.ThrowsAsync<CollectionFullException>(() => f.Run(new CreateDraftFile { Name = "a", SizeBytes = 1 }));
        Assert.Empty(f.Minter.Mints);
    }

    [Fact]
    public async Task OneSlotLeft_DraftMinted() // D-37
    {
        var f = new Fixture(Collection(), new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000 });
        f.Store.EntryCount = Collection_MaxEntries - 1;

        var result = await f.Run(new CreateDraftFile { Name = "a", SizeBytes = 1 });

        Assert.NotNull(result);
    }

    [Fact]
    public async Task ClosedAndFull_ClosedWins() // D-37: closed keeps precedence
    {
        var f = new Fixture(Collection(CollectionStatus.Closed), new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000 });
        f.Store.EntryCount = Collection_MaxEntries;

        await Assert.ThrowsAsync<CollectionClosedException>(() => f.Run(new CreateDraftFile { Name = "a", SizeBytes = 1 }));
    }

    private const int Collection_MaxEntries = wa.domain.Collection.MaxEntries;

    [Fact]
    public async Task PastDue_ReturnsDraft_AC026_5()
    {
        var f = new Fixture(Collection(CollectionStatus.PastDue), new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000 });

        var result = await f.Run(new CreateDraftFile { Name = "a", SizeBytes = 1 });

        Assert.NotNull(result);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("ABCDEFGH")]
    [InlineData("")]
    public async Task MalformedLink_ReturnsNull_WithoutStoreCall(string linkId)
    {
        var f = new Fixture(Collection(), new LimitsRecord());

        var result = await f.Handler.Handle(new CreateSubmissionDraftCommand(linkId, []), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, f.Store.Calls);
    }

    [Fact]
    public async Task UnknownLink_ReturnsNull()
    {
        var f = new Fixture(null, new LimitsRecord());

        Assert.Null(await f.Run());
        Assert.Equal(1, f.Store.Calls);
    }

    [Fact]
    public async Task OneSasPerFile_TwoHourTtl_DistinctFileIds()
    {
        var f = new Fixture(Collection(), new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000 });

        var result = await f.Run(new CreateDraftFile { Name = "a", SizeBytes = 1 }, new CreateDraftFile { Name = "b", SizeBytes = 2 });

        Assert.NotNull(result);
        Assert.Equal(7200, result.ExpiresInSec);
        Assert.Equal(2, result.Files.Count);
        Assert.Equal(2, result.Files.Select(x => x.FileId).Distinct().Count());
        Assert.Equal(2, f.Minter.Mints.Count);
        Assert.All(f.Minter.Mints, m => Assert.Equal(result.DraftId.ToString("n"), m.DraftId));
    }

    [Fact]
    public async Task ZeroFiles_ReturnsDraftWithNoFiles()
    {
        var f = new Fixture(Collection(), new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000 });

        var result = await f.Run();

        Assert.NotNull(result);
        Assert.Empty(result.Files);
    }

    private static Collection Collection(byte status = CollectionStatus.Open) =>
        new() { Id = Guid.NewGuid(), OwnerAppUserId = Guid.NewGuid(), Title = "T", LinkId = Link, Status = status };

    private sealed class Fixture
    {
        public Fixture(Collection? found, LimitsRecord limits)
        {
            Store = new StubStore(found);
            Minter = new StubMinter();
            Handler = new CreateSubmissionDraftHandler(Store, new StubOwnerLimits(limits), Minter);
        }

        public StubStore Store { get; }
        public StubMinter Minter { get; }
        public CreateSubmissionDraftHandler Handler { get; }

        public Task<CreateDraftResult?> Run(params CreateDraftFile[] files) =>
            Handler.Handle(new CreateSubmissionDraftCommand(Link, files), CancellationToken.None);
    }

    private sealed class StubStore(Collection? found) : ISubmissionStore
    {
        public int Calls { get; private set; }

        public Task<SubmissionTarget?> FindTargetAsync(string linkId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(found is null ? null : new SubmissionTarget(found, "Ana"));
        }

        public int EntryCount { get; set; }

        public Task<int> CountEntriesAsync(Guid collectionId, CancellationToken ct) => Task.FromResult(EntryCount);

        public Task<bool> SaveEntryAsync(CollectionEntry entry, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, int maxEntries, CancellationToken ct) =>
            throw new InvalidOperationException("A draft must not write a row (EC-026-4).");
    }

    private sealed class StubOwnerLimits(LimitsRecord limits) : IOwnerPlanLimits
    {
        public Task<LimitsRecord> ForOwnerAsync(Guid ownerAppUserId, CancellationToken ct) => Task.FromResult(limits);
    }

    private sealed class StubMinter : IBlobSasMinter
    {
        public List<(string DraftId, string FileId)> Mints { get; } = [];

        public Uri MintDraftUpload(string draftId, string fileId)
        {
            Mints.Add((draftId, fileId));
            return new Uri($"https://stub.blob.local/staging/{draftId}/f/{fileId}?sig=x");
        }

        public Uri MintRecipientFile(string transferId, string fileId, string respContentDisposition) => throw new NotSupportedException();

        public Uri MintRecipientZip(string transferId) => throw new NotSupportedException();
    }
}
