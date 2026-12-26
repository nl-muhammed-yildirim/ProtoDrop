using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>US-033-01: <see cref="IDocumentFinalSource"/> over <see cref="WaDbContext"/>, shared by the API handler and the worker. Registered as a singleton; opens a fresh context per call.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class DocumentFinalSource(IDbContextFactory<WaDbContext> factory) : IDocumentFinalSource
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<DocumentFinalContext?> GetAsync(Guid documentId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var head = await (
            from d in db.Set<Document>().AsNoTracking()
            join b in db.Set<BlobRef>().AsNoTracking() on (d.PdfBlobRefId ?? d.SourceBlobRefId) equals b.Id
            where d.Id == documentId
            select new { d.OwnerAppUserId, d.Status, b.BlobPath })
            .FirstOrDefaultAsync(ct);
        if (head is null) return null;

        var signers = await (
            from r in db.Set<DocumentRecipient>().AsNoTracking()
            join s in db.Set<Signature>().AsNoTracking() on r.Id equals s.DocumentRecipientId
            join sb in db.Set<BlobRef>().AsNoTracking() on s.SigBlobRefId equals sb.Id
            where r.DocumentId == documentId && r.Status == DocumentRecipientStatus.Signed
            orderby r.Order
            select new FinalSigner(r.Order, sb.BlobPath, s.PageNumber, s.SignedAtUtc))
            .ToListAsync(ct);

        return new DocumentFinalContext(head.OwnerAppUserId, head.Status, head.BlobPath, signers);
    }
}
