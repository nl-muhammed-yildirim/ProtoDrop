using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-030-01: <see cref="IDocumentStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class DocumentStore(IDbContextFactory<WaDbContext> factory) : IDocumentStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Document>().AsNoTracking().AnyAsync(d => d.LinkId == linkId, ct);
    }

    /// <inheritdoc />
    public async Task AddAsync(Document document, BlobRef blobRef, IReadOnlyList<DocumentRecipient> recipients, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        db.Set<BlobRef>().Add(blobRef);
        db.Set<Document>().Add(document);
        db.Set<DocumentRecipient>().AddRange(recipients);
        await db.SaveChangesAsync(ct); // one save = one transaction
    }

    /// <inheritdoc />
    public async Task<DocumentWithRecipients?> FindByLinkIdAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var document = await db.Set<Document>().AsNoTracking().FirstOrDefaultAsync(d => d.LinkId == linkId, ct);
        if (document is null) return null;

        var recipients = await db.Set<DocumentRecipient>().AsNoTracking()
            .Where(r => r.DocumentId == document.Id)
            .OrderBy(r => r.Order)
            .ToListAsync(ct);
        return new DocumentWithRecipients(document, recipients);
    }
}
