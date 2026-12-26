using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.UseCases.Documents;

namespace wa.application.unit.Documents;

/// <summary>T-033-01-02 (D-40): the f-document-retention handler. The stubs share one call log, so order is asserted.</summary>
public class DeleteEndedDocumentsHandlerTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 3, 0, 5, DateTimeKind.Utc);

    private readonly List<string> _log = [];
    private readonly Guid _first = Guid.NewGuid();
    private readonly Guid _second = Guid.NewGuid();
    private readonly StubStore _store;
    private readonly StubBlobs _blobs;

    public DeleteEndedDocumentsHandlerTests()
    {
        _store = new StubStore(_log);
        _blobs = new StubBlobs(_log);
    }

    private Task<int> Run() =>
        new DeleteEndedDocumentsHandler(_store, _blobs, NullLogger<DeleteEndedDocumentsHandler>.Instance).RunAsync(Now, CancellationToken.None);

    private static string File(Guid id) => $"documents/{id:N}/source.pdf";

    [Fact]
    public async Task ClaimLost_ReturnsZero_TouchesNothing() // AC 3
    {
        _store.Claim = false;
        _store.Due.Add(_first);

        Assert.Equal(0, await Run());
        Assert.Equal(["claim"], _log);
    }

    [Fact]
    public async Task Due_DeletesFilesThenRows_FinalPdfLast_ThenFinalFilesAgain() // AC 1
    {
        _store.Due.Add(_first);

        Assert.Equal(1, await Run());

        var marker = "blob " + BlobPaths.DocumentFinalFailedMarker(_first);
        var final = "blob " + BlobPaths.DocumentFinal(_first);
        Assert.Equal(["claim", "due", "paths", "blob " + File(_first), marker, final, $"rows {_first}", marker, final, "due", "complete"], _log);
    }

    [Fact]
    public async Task Cutoff_Is90DaysBeforeNow()
    {
        await Run();

        Assert.Equal(Now.AddDays(-90), _store.Cutoff);
    }

    [Fact]
    public async Task FileDeleteFails_RowsKept_OthersContinue_NoEndlessLoop()
    {
        _store.Due.AddRange([_first, _second]);
        _blobs.Fail = p => p == File(_first);

        Assert.Equal(1, await Run());
        Assert.DoesNotContain($"rows {_first}", _log);
        Assert.Contains($"rows {_second}", _log);
    }

    [Fact]
    public async Task RowDeleteFails_NotCounted_OthersContinue()
    {
        _store.Due.AddRange([_first, _second]);
        _store.FailRows = _first;

        Assert.Equal(1, await Run());
        Assert.Contains($"rows {_second}", _log);
    }

    [Fact]
    public async Task CleanupAfterCommitFails_StillCounted()
    {
        _store.Due.Add(_first);
        _blobs.Fail = _ => _log.Contains($"rows {_first}");

        Assert.Equal(1, await Run());
    }

    [Fact]
    public async Task ClaimCompleted_EvenWhenGetDueThrows()
    {
        _store.ThrowOnDue = true;

        await Assert.ThrowsAsync<InvalidOperationException>(Run);
        Assert.Equal("complete", _log[^1]);
    }

    private sealed class StubStore(List<string> log) : IDocumentRetentionStore
    {
        public bool Claim { get; set; } = true;
        public bool ThrowOnDue { get; set; }
        public Guid? FailRows { get; set; }
        public DateTime Cutoff { get; private set; }
        public List<Guid> Due { get; } = [];

        public Task<bool> TryClaimAsync(DateTime windowStartUtc, DateTime lockUntilUtc, CancellationToken ct)
        {
            log.Add("claim");
            return Task.FromResult(Claim);
        }

        public Task CompleteClaimAsync(DateTime windowStartUtc, CancellationToken ct)
        {
            log.Add("complete");
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Guid>> GetDueAsync(DateTime cutoffUtc, IReadOnlyCollection<Guid> skip, int batchSize, CancellationToken ct)
        {
            log.Add("due");
            Cutoff = cutoffUtc;
            if (ThrowOnDue) throw new InvalidOperationException("sql down");
            return Task.FromResult<IReadOnlyList<Guid>>(Due.Where(id => !skip.Contains(id)).Take(batchSize).ToList());
        }

        public Task<IReadOnlyList<string>> GetFilePathsAsync(Guid documentId, CancellationToken ct)
        {
            log.Add("paths");
            return Task.FromResult<IReadOnlyList<string>>([File(documentId)]);
        }

        public Task<bool> DeleteRowsAsync(Guid documentId, DateTime nowUtc, CancellationToken ct)
        {
            if (FailRows == documentId) throw new InvalidOperationException("foreign key");
            log.Add($"rows {documentId}");
            Due.Remove(documentId);
            return Task.FromResult(true);
        }
    }

    private sealed class StubBlobs(List<string> log) : IBlobStore
    {
        public Func<string, bool> Fail { get; set; } = _ => false;

        public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
        {
            if (Fail(path)) throw new IOException("storage down");
            log.Add("blob " + path);
            return Task.CompletedTask;
        }

        public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
