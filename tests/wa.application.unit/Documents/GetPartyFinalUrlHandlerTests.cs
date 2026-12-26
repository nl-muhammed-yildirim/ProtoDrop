using Azure;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-033-02 (AC-033-2, D-40): the personal final-document lookup — the token is the permission.</summary>
public class GetPartyFinalUrlHandlerTests
{
    private const string LinkId = "abcd2345";
    private readonly SignerLinkTokens _tokens = new(wa.application.unit.Albums.AlbumWorld.Key);
    private readonly Document _doc = new() { Id = Guid.NewGuid(), OwnerAppUserId = Guid.NewGuid(), Title = "NDA", LinkId = LinkId, Status = DocumentStatus.Completed };
    private readonly DocumentRecipient _signed = new() { Id = Guid.NewGuid(), Address = "maria@example.com", Order = 1, Status = DocumentRecipientStatus.Signed };
    private readonly DocumentRecipient _pending = new() { Id = Guid.NewGuid(), Address = "joao@example.com", Order = 2, Status = DocumentRecipientStatus.Pending };
    private readonly StubDocumentStore _store = new();
    private readonly StubBlobs _blobs = new();
    private readonly StubMinter _minter = new();
    private readonly RecordingFinalTrigger _trigger = new();
    private readonly StubExpiry _expiry = new();

    public GetPartyFinalUrlHandlerTests() => _store.Found = new DocumentWithRecipients(_doc, [_signed, _pending]);

    private Task<DocumentFinalUrlResult?> Run(string? token, string linkId = LinkId) =>
        new GetPartyFinalUrlHandler(_store, _tokens, _blobs, _minter, _trigger, _expiry)
            .Handle(new GetPartyFinalUrlQuery(linkId, token ?? "x"), CancellationToken.None);

    [Fact]
    public async Task OwnerToken_FileExists_Ok_NoTrigger() // AC-033-2 working link
    {
        _blobs.Exists = true;

        var r = await Run(_tokens.CreateFinal(_doc.Id, _doc.OwnerAppUserId));

        Assert.Equal(DocumentFinalState.Ok, r!.State);
        Assert.Equal(_minter.Url, r.Url);
        Assert.Equal(_doc.Id, Assert.Single(_minter.Minted));
        Assert.Empty(_trigger.Fired);
    }

    [Fact]
    public async Task SignerToken_FileExists_Ok()
    {
        _blobs.Exists = true;

        var r = await Run(_tokens.CreateFinal(_doc.Id, _signed.Id));

        Assert.Equal(DocumentFinalState.Ok, r!.State);
    }

    [Fact]
    public async Task FileMissing_Generating_FiresTriggerOnce()
    {
        var r = await Run(_tokens.CreateFinal(_doc.Id, _signed.Id));

        Assert.Equal(DocumentFinalState.Generating, r!.State);
        Assert.Equal(2, r.PollAfterSec);
        Assert.Equal(_doc.Id, Assert.Single(_trigger.Fired));
    }

    [Fact]
    public async Task Blob503_StorageUnavailable()
    {
        _blobs.Throw503 = true;

        var r = await Run(_tokens.CreateFinal(_doc.Id, _signed.Id));

        Assert.Equal(DocumentFinalState.StorageUnavailable, r!.State);
    }

    [Fact]
    public async Task UnknownLink_NotCompleted_BadToken_ReturnNull_NoTrigger()
    {
        var good = _tokens.CreateFinal(_doc.Id, _signed.Id);

        Assert.Null(await Run(good, linkId: "zzzz2345"));
        Assert.Null(await Run(_tokens.CreateFinal(Guid.NewGuid(), _signed.Id))); // a token of another document
        Assert.Null(await Run(_tokens.Create(_signed.Id))); // a signer-link token
        Assert.Null(await Run(_tokens.CreateFinal(_doc.Id, Guid.NewGuid()))); // a random party
        Assert.Null(await Run(_tokens.CreateFinal(_doc.Id, _pending.Id))); // a Pending recipient
        Assert.Null(await Run(null));
        foreach (var status in new[] { DocumentStatus.Sending, DocumentStatus.Voided })
        {
            _doc.Status = status;
            Assert.Null(await Run(good));
        }

        Assert.Empty(_trigger.Fired);
        Assert.Empty(_minter.Minted);
    }

    [Fact]
    public async Task Deleted_ValidToken_Expired_NoTrigger() // EC-033-3
    {
        _store.Found = null;
        _expiry.Linked = (LinkId, _doc.Id);

        var r = await Run(_tokens.CreateFinal(_doc.Id, _signed.Id));

        Assert.Equal(DocumentFinalState.Expired, r!.State);
        Assert.Empty(_trigger.Fired);
    }

    [Fact]
    public async Task Deleted_BadToken_ReturnsNull()
    {
        _store.Found = null;
        _expiry.Linked = (LinkId, _doc.Id);

        Assert.Null(await Run(_tokens.CreateFinal(Guid.NewGuid(), _signed.Id)));
        Assert.Null(await Run(null));
    }

    private sealed class StubBlobs : IBlobStore
    {
        public bool Exists { get; set; }
        public bool Throw503 { get; set; }

        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
        {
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
        public (string LinkId, Guid Document)? Linked { get; set; }

        public Task<bool> IsExpiredForOwnerAsync(Guid documentId, Guid ownerId, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> FindExpiredByLinkAsync(string linkId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>(Linked is { } l && l.LinkId == linkId ? [l.Document] : []);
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
