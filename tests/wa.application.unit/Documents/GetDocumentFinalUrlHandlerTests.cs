using Azure;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-033-01 (AC-033-3, EC-033-4): the owner's final-document lookup.</summary>
public class GetDocumentFinalUrlHandlerTests
{
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _docId = Guid.NewGuid();
    private readonly StubSource _source = new();
    private readonly StubBlobs _blobs = new();
    private readonly StubMinter _minter = new();
    private readonly RecordingFinalTrigger _trigger = new();
    private readonly StubExpiry _expiry = new();
    private bool _sign = true;

    public GetDocumentFinalUrlHandlerTests() => _source.Context = new DocumentFinalContext(_owner, DocumentStatus.Completed, "documents/x/source.pdf", []);

    private Task<DocumentFinalUrlResult?> Run(Guid? user = null, string? id = null) =>
        new GetDocumentFinalUrlHandler(_source, _blobs, _minter, _trigger, new StubSignPlan(_sign), _expiry)
            .Handle(new GetDocumentFinalUrlQuery(user ?? _owner, id ?? _docId.ToString("n")), CancellationToken.None);

    [Fact]
    public async Task PlanWithoutSign_Throws403()
    {
        _sign = false;

        await Assert.ThrowsAsync<DocumentForbiddenException>(() => Run());
    }

    [Fact]
    public async Task ForeignOwner_UnknownId_MalformedId_ReturnNull()
    {
        Assert.Null(await Run(user: Guid.NewGuid()));
        _source.Context = null;
        Assert.Null(await Run());
        Assert.Null(await Run(id: "not-a-guid"));
        Assert.Empty(_trigger.Fired);
    }

    [Fact]
    public async Task Voided_ReturnsNull_NoTrigger() // EC-033-4
    {
        _source.Context = _source.Context! with { Status = DocumentStatus.Voided };

        Assert.Null(await Run());
        Assert.Empty(_trigger.Fired);
    }

    [Fact]
    public async Task Completed_FileMissing_Generating_FiresTriggerOnce()
    {
        var r = await Run();

        Assert.Equal(DocumentFinalState.Generating, r!.State);
        Assert.Equal(2, r.PollAfterSec);
        Assert.Equal(_docId, Assert.Single(_trigger.Fired));
    }

    [Fact]
    public async Task FileExists_ReturnsMintedUrl_NoTrigger() // AC-033-3
    {
        _blobs.Exists = true;

        var r = await Run();

        Assert.Equal(DocumentFinalState.Ok, r!.State);
        Assert.Equal(_minter.Url, r.Url);
        Assert.Equal(_docId, Assert.Single(_minter.Minted));
        Assert.Equal(BlobPaths.DocumentFinal(_docId), Assert.Single(_blobs.ExistsPaths));
        Assert.Empty(_trigger.Fired);
    }

    [Fact]
    public async Task Blob503_StorageUnavailable()
    {
        _blobs.Throw503 = true;

        var r = await Run();

        Assert.Equal(DocumentFinalState.StorageUnavailable, r!.State);
    }

    [Fact]
    public async Task Deleted_OwnerGetsExpired_NoTrigger() // EC-033-3
    {
        _source.Context = null;
        _expiry.Owned = (_docId, _owner);

        var r = await Run();

        Assert.Equal(DocumentFinalState.Expired, r!.State);
        Assert.Empty(_trigger.Fired);
    }

    [Fact]
    public async Task Deleted_ForeignUser_ReturnsNull()
    {
        _source.Context = null;
        _expiry.Owned = (_docId, _owner);

        Assert.Null(await Run(user: Guid.NewGuid()));
    }

    private sealed class StubSource : IDocumentFinalSource
    {
        public DocumentFinalContext? Context { get; set; }

        public Task<DocumentFinalContext?> GetAsync(Guid documentId, CancellationToken ct) => Task.FromResult(Context);
    }

    private sealed class StubBlobs : IBlobStore
    {
        public bool Exists { get; set; }
        public bool Throw503 { get; set; }
        public List<string> ExistsPaths { get; } = [];

        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
        {
            ExistsPaths.Add(path);
            if (Throw503) throw new RequestFailedException(503, "down");
            return Task.FromResult(Exists);
        }

        public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubExpiry : IDocumentExpirySource
    {
        public (Guid Document, Guid Owner)? Owned { get; set; }

        public Task<bool> IsExpiredForOwnerAsync(Guid documentId, Guid ownerId, CancellationToken ct) => Task.FromResult(Owned == (documentId, ownerId));

        public Task<IReadOnlyList<Guid>> FindExpiredByLinkAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubMinter : IDocumentFinalSasMinter
    {
        public Uri Url { get; } = new("https://blob.example/final.pdf?sp=r&sig=x");
        public List<Guid> Minted { get; } = [];

        public Uri MintDocumentFinal(Guid documentId)
        {
            Minted.Add(documentId);
            return Url;
        }
    }
}
