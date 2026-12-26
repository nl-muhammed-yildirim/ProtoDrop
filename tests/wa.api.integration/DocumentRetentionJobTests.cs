using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.UseCases.Documents;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// T-033-01-02 (D-40): the f-document-retention handler against real SQL. Fresh SQL 2022 per fact; rows are seeded now and the run is
/// moved into the future; the blob store is a recording stub.
/// </summary>
public class DocumentRetentionJobTests : IAsyncLifetime
{
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private DbContextOptions<WaDbContext> _options = null!;
    private Guid _ownerId;
    private readonly RecordingBlobs _blobs = new();

    public async Task InitializeAsync()
    {
        _sql = new SharedMsSql();
        await _sql.StartAsync();
        _options = new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(_sql.GetConnectionString()).Options;
        _db = new WaDbContext(_options);
        await _db.Database.MigrateAsync();
        var planId = await _db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        _ownerId = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = _ownerId, Email = "retention@x.com", DisplayName = "U", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
    }

    public enum End
    {
        Completed,
        Declined,
        Voided,
    }

    private Task<int> RunAsync(int daysFromNow) => RunAtAsync(DateTime.UtcNow.AddDays(daysFromNow));

    private Task<int> RunAtAsync(DateTime nowUtc) =>
        new DeleteEndedDocumentsHandler(
            new DocumentRetentionStore(new WaDbContextFactory(_options), TimeProvider.System),
            _blobs,
            NullLogger<DeleteEndedDocumentsHandler>.Instance).RunAsync(nowUtc, CancellationToken.None);

    /// <summary>The stored end time: the last signature, or the Declined/Voided audit entry.</summary>
    private async Task<DateTime> EndedAtAsync(End end, Guid documentId)
    {
        await using var fresh = new WaDbContext(_options);
        if (end != End.Completed)
            return await fresh.Set<AuditEntry>().Where(a => a.DocumentId == documentId).Select(a => a.AtUtc).SingleAsync();
        var recipients = fresh.Set<DocumentRecipient>().Where(r => r.DocumentId == documentId);
        return await fresh.Set<Signature>().Where(s => recipients.Any(r => r.Id == s.DocumentRecipientId)).MaxAsync(s => s.SignedAtUtc);
    }

    private BlobRef AddBlob(string path)
    {
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = path, SizeBytes = 1, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
        _db.Set<BlobRef>().Add(blob);
        return blob;
    }

    private void Sign(Document doc, DocumentRecipient recipient)
    {
        var blob = AddBlob(BlobPaths.DocumentSignature(doc.Id, recipient.Id));
        recipient.Status = DocumentRecipientStatus.Signed;
        recipient.SignedAtUtc = DateTime.UtcNow;
        _db.Set<Signature>().Add(new Signature { Id = Guid.NewGuid(), DocumentRecipientId = recipient.Id, Method = SignMethod.Draw, SigBlobRefId = blob.Id, PageNumber = 1, SignedAtUtc = DateTime.UtcNow });
    }

    /// <summary>Seeds a two-signer document with one audit entry and returns it with the recipients.</summary>
    private async Task<(Document Doc, DocumentRecipient[] Recipients)> SeedAsync(byte status, string link, int signatures = 0, byte? auditType = null)
    {
        var id = Guid.NewGuid();
        var source = AddBlob(BlobPaths.DocumentSource(id));
        var doc = new Document { Id = id, OwnerAppUserId = _ownerId, Title = "NDA", LinkId = link, SourceBlobRefId = source.Id, Status = status, CreatedAtUtc = DateTime.UtcNow };
        _db.Set<Document>().Add(doc);
        DocumentRecipient[] recipients =
        [
            new() { Id = Guid.NewGuid(), DocumentId = id, Address = "a@example.com", Order = 1, Status = DocumentRecipientStatus.Pending },
            new() { Id = Guid.NewGuid(), DocumentId = id, Address = "b@example.com", Order = 2, Status = DocumentRecipientStatus.Pending },
        ];
        _db.Set<DocumentRecipient>().AddRange(recipients);
        for (var i = 0; i < signatures; i++) Sign(doc, recipients[i]);
        _db.Set<AuditEntry>().Add(new AuditEntry { DocumentId = id, Type = auditType ?? AuditEntryType.Viewed, AtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return (doc, recipients);
    }

    private Task<(Document Doc, DocumentRecipient[] Recipients)> SeedEndedAsync(End end, string link) => end switch
    {
        End.Completed => SeedAsync(DocumentStatus.Completed, link, signatures: 2),
        End.Declined => SeedAsync(DocumentStatus.Signed, link, signatures: 1, auditType: AuditEntryType.Declined),
        _ => SeedAsync(DocumentStatus.Voided, link, auditType: AuditEntryType.Voided),
    };

    private async Task<int> RowsOfAsync(Guid documentId)
    {
        await using var fresh = new WaDbContext(_options);
        var prefix = $"documents/{documentId:N}/";
        var recipients = fresh.Set<DocumentRecipient>().Where(r => r.DocumentId == documentId);
        return await fresh.Set<Document>().CountAsync(d => d.Id == documentId)
            + await recipients.CountAsync()
            + await fresh.Set<Signature>().CountAsync(s => recipients.Any(r => r.Id == s.DocumentRecipientId))
            + await fresh.Set<AuditEntry>().CountAsync(a => a.DocumentId == documentId)
            + await fresh.Set<BlobRef>().CountAsync(b => b.BlobPath.StartsWith(prefix));
    }

    private async Task<int> MarkersAsync()
    {
        await using var fresh = new WaDbContext(_options);
        return await fresh.Set<JobRun>().CountAsync(j => j.JobKey.StartsWith("document-expired"));
    }

    [Theory]
    [InlineData(End.Completed)]
    [InlineData(End.Declined)]
    [InlineData(End.Voided)]
    public async Task EndedOver90DaysAgo_RowsAuditAndFilesGone(End end) // AC 1
    {
        var (doc, recipients) = await SeedEndedAsync(end, "abcd2345");

        Assert.Equal(1, await RunAsync(91));

        Assert.Equal(0, await RowsOfAsync(doc.Id));
        await using var fresh = new WaDbContext(_options);
        Assert.Equal(0, await fresh.Set<Signature>().CountAsync());
        Assert.Equal(0, await fresh.Set<BlobRef>().CountAsync());
        Assert.Contains(BlobPaths.DocumentSource(doc.Id), _blobs.Deleted);
        Assert.All(recipients, r => Assert.Contains(BlobPaths.DocumentSignature(doc.Id, r.Id), _blobs.Deleted));
        Assert.Contains(BlobPaths.DocumentFinal(doc.Id), _blobs.Deleted);
        Assert.Contains(BlobPaths.DocumentFinalFailedMarker(doc.Id), _blobs.Deleted);
    }

    [Theory]
    [InlineData(End.Completed)]
    [InlineData(End.Declined)]
    [InlineData(End.Voided)]
    public async Task EndedExactly90DaysAgo_Deleted(End end) // AC 1, boundary
    {
        var (doc, _) = await SeedEndedAsync(end, "abcd2345");
        var endedAt = await EndedAtAsync(end, doc.Id);

        Assert.Equal(1, await RunAtAsync(DateTime.SpecifyKind(endedAt, DateTimeKind.Utc).AddDays(DocumentRetention.Days)));

        Assert.Equal(0, await RowsOfAsync(doc.Id));
    }

    [Fact]
    public async Task StillWaiting_NothingDeleted() // AC 2
    {
        var draft = await SeedAsync(DocumentStatus.Draft, "draft234");
        var sending = await SeedAsync(DocumentStatus.Sending, "sendng23");
        var pending = await SeedAsync(DocumentStatus.Signed, "signed23", signatures: 1);

        Assert.Equal(0, await RunAsync(365));

        Assert.True(await RowsOfAsync(draft.Doc.Id) > 0);
        Assert.True(await RowsOfAsync(sending.Doc.Id) > 0);
        Assert.True(await RowsOfAsync(pending.Doc.Id) > 0);
        Assert.Empty(_blobs.Deleted);
    }

    [Theory]
    [InlineData(End.Completed)]
    [InlineData(End.Declined)]
    [InlineData(End.Voided)]
    public async Task EndedUnder90DaysAgo_NothingDeleted(End end)
    {
        var (doc, _) = await SeedEndedAsync(end, "abcd2345");

        Assert.Equal(0, await RunAsync(89));

        Assert.True(await RowsOfAsync(doc.Id) > 0);
        Assert.Empty(_blobs.Deleted);
    }

    [Fact]
    public async Task SameWindowTwice_SecondRunChangesNothing() // AC 3
    {
        await SeedEndedAsync(End.Completed, "abcd2345");
        var at = DateTime.UtcNow.AddDays(91);
        var handler = new DeleteEndedDocumentsHandler(
            new DocumentRetentionStore(new WaDbContextFactory(_options), TimeProvider.System), _blobs, NullLogger<DeleteEndedDocumentsHandler>.Instance);
        Assert.Equal(1, await handler.RunAsync(at, CancellationToken.None));
        var (late, _) = await SeedEndedAsync(End.Voided, "late2345");
        var deletes = _blobs.Deleted.Count;

        Assert.Equal(0, await handler.RunAsync(at, CancellationToken.None));

        Assert.True(await RowsOfAsync(late.Id) > 0);
        Assert.Equal(deletes, _blobs.Deleted.Count);
    }

    [Fact]
    public async Task OtherDocument_Untouched()
    {
        var (gone, _) = await SeedEndedAsync(End.Completed, "abcd2345");
        var (waiting, _) = await SeedAsync(DocumentStatus.Signed, "wait2345", signatures: 1);
        var before = await RowsOfAsync(waiting.Id);

        Assert.Equal(1, await RunAsync(91));

        Assert.Equal(0, await RowsOfAsync(gone.Id));
        Assert.Equal(before, await RowsOfAsync(waiting.Id));
        Assert.DoesNotContain(_blobs.Deleted, p => p.Contains(waiting.Id.ToString("N"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tombstone_OnlyForCompleted()
    {
        await SeedEndedAsync(End.Declined, "decl2345");
        await SeedEndedAsync(End.Voided, "void2345");
        var (completed, _) = await SeedEndedAsync(End.Completed, "done2345");

        Assert.Equal(3, await RunAsync(91));

        Assert.Equal(2, await MarkersAsync());
        var expiry = new DocumentExpirySource(new WaDbContextFactory(_options));
        Assert.True(await expiry.IsExpiredForOwnerAsync(completed.Id, _ownerId, default));
        Assert.Equal([completed.Id], await expiry.FindExpiredByLinkAsync("done2345", default));
        Assert.Empty(await expiry.FindExpiredByLinkAsync("void2345", default));
    }

    private sealed class RecordingBlobs : IBlobStore
    {
        public List<string> Deleted { get; } = [];

        public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
        {
            Deleted.Add(path);
            return Task.CompletedTask;
        }

        public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
