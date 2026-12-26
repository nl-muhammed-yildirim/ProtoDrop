using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.Blob;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// T-033-01-02 (D-40): worker-side adapter for <see cref="IDocumentRetentionStore"/> (f-document-retention, TA-6.1). A fresh WaDbContext per call.
/// The one sanctioned place that deletes audit rows, so nothing else belongs in this file.
/// </summary>
public sealed class DocumentRetentionStore : IDocumentRetentionStore
{
    private const string JobKey = "document-retention";

    private readonly IDbContextFactory<WaDbContext> _factory;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new instance of the <see cref="DocumentRetentionStore"/> class.</summary>
    /// <param name="factory">Factory that creates a short-lived database context per call.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="factory"/> or <paramref name="timeProvider"/> is null.</exception>
    public DocumentRetentionStore(IDbContextFactory<WaDbContext> factory, TimeProvider timeProvider)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <inheritdoc />
    public async Task<bool> TryClaimAsync(DateTime windowStartUtc, DateTime lockUntilUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO [JobRun] ([JobKey], [RunAtUtc], [LockUntilUtc]) VALUES ({0}, {1}, {2})",
                [JobKey, windowStartUtc, lockUntilUtc], ct);
            return true;
        }
        catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
        {
            return false; // another instance claimed this window
        }
    }

    /// <inheritdoc />
    public async Task CompleteClaimAsync(DateTime windowStartUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var jobRun = await db.Set<JobRun>().FindAsync([JobKey, windowStartUtc], ct);
        if (jobRun is not null)
        {
            jobRun.FinishedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetDueAsync(DateTime cutoffUtc, IReadOnlyCollection<Guid> skip, int batchSize, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var skipped = skip.ToArray();
        return await DueQuery(db, cutoffUtc)
            .Where(d => !skipped.Contains(d.Id))
            .OrderBy(d => d.CreatedAtUtc)
            .ThenBy(d => d.Id)
            .Take(batchSize)
            .Select(d => d.Id)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetFilePathsAsync(Guid documentId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var doc = await db.Set<Document>().AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new { d.SourceBlobRefId, d.PdfBlobRefId })
            .FirstOrDefaultAsync(ct);
        if (doc is null) return [];

        var recipientIds = await db.Set<DocumentRecipient>().AsNoTracking()
            .Where(r => r.DocumentId == documentId)
            .Select(r => r.Id)
            .ToListAsync(ct);
        var blobIds = await SignatureBlobIds(db, documentId).ToListAsync(ct);
        blobIds.Add(doc.SourceBlobRefId);
        if (doc.PdfBlobRefId is { } pdfId) blobIds.Add(pdfId);

        var paths = await db.Set<BlobRef>().AsNoTracking()
            .Where(b => blobIds.Contains(b.Id))
            .Select(b => b.BlobPath)
            .ToListAsync(ct);

        // Built from the signer ids too: catches an image whose sign transaction rolled back.
        return paths.Concat(recipientIds.Select(r => BlobPaths.DocumentSignature(documentId, r))).Distinct().ToList();
    }

    /// <inheritdoc />
    public async Task<bool> DeleteRowsAsync(Guid documentId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var doc = await db.Set<Document>().AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new { d.OwnerAppUserId, d.LinkId, d.Status, d.SourceBlobRefId, d.PdfBlobRefId })
            .FirstOrDefaultAsync(ct);
        if (doc is null) return false;

        // Read before the delete: the cascade removes the Signature rows that point at these.
        var blobIds = await SignatureBlobIds(db, documentId).ToListAsync(ct);
        blobIds.Add(doc.SourceBlobRefId);
        if (doc.PdfBlobRefId is { } pdfId) blobIds.Add(pdfId);

        // Foreign-key order: AuditEntry -> Document (cascades signers and signatures) -> BlobRef.
        await db.Set<AuditEntry>().Where(a => a.DocumentId == documentId).ExecuteDeleteAsync(ct);
        if (await db.Set<Document>().Where(d => d.Id == documentId).ExecuteDeleteAsync(ct) == 0)
            return false; // another run won; the disposed transaction rolls back
        await db.Set<BlobRef>().Where(b => blobIds.Contains(b.Id)).ExecuteDeleteAsync(ct);

        if (doc.Status == DocumentStatus.Completed)
        {
            db.Set<JobRun>().AddRange(
                Marker(DocumentRetention.OwnerExpiredKey(documentId, doc.OwnerAppUserId), nowUtc),
                Marker(DocumentRetention.LinkExpiredKey(doc.LinkId, documentId), nowUtc));
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }

    // A durable JobRun row (RunAtUtc = Unix epoch) that only records "this was deleted" (EC-033-3).
    private static JobRun Marker(string key, DateTime nowUtc) =>
        new() { JobKey = key, RunAtUtc = DateTime.UnixEpoch, LockUntilUtc = nowUtc, FinishedAtUtc = nowUtc };

    private static IQueryable<Guid> SignatureBlobIds(WaDbContext db, Guid documentId) =>
        from r in db.Set<DocumentRecipient>()
        join s in db.Set<Signature>() on r.Id equals s.DocumentRecipientId
        where r.DocumentId == documentId
        select s.SigBlobRefId;

    // Ended = last signature (Completed) or the Declined/Voided audit entry; a document still waiting never matches.
    private static IQueryable<Document> DueQuery(WaDbContext db, DateTime cutoffUtc)
    {
        var signed = from r in db.Set<DocumentRecipient>()
                     join s in db.Set<Signature>() on r.Id equals s.DocumentRecipientId
                     select new { r.DocumentId, s.SignedAtUtc };
        return db.Set<Document>().AsNoTracking().Where(d =>
            (d.Status == DocumentStatus.Completed
                && signed.Any(x => x.DocumentId == d.Id)
                && !signed.Any(x => x.DocumentId == d.Id && x.SignedAtUtc > cutoffUtc))
            || ((d.Status == DocumentStatus.Sending || d.Status == DocumentStatus.Signed || d.Status == DocumentStatus.Voided)
                && db.Set<AuditEntry>().Any(a => a.DocumentId == d.Id
                    && (a.Type == AuditEntryType.Declined || a.Type == AuditEntryType.Voided)
                    && a.AtUtc <= cutoffUtc)));
    }
}
