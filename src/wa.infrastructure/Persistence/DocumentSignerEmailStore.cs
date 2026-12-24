using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>US-030-01: <see cref="IDocumentSignerEmailStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class DocumentSignerEmailStore(IDbContextFactory<WaDbContext> factory) : IDocumentSignerEmailStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<DocumentSignerEmailContext?> GetAsync(Guid documentId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var head = await (
            from d in db.Set<Document>().AsNoTracking()
            join u in db.Set<AppUser>().AsNoTracking() on d.OwnerAppUserId equals u.Id
            where d.Id == documentId
            select new { d.Title, d.LinkId, d.Status, u.Email, u.DisplayName, d.OwnerAppUserId })
            .FirstOrDefaultAsync(ct);
        if (head is null) return null;

        var next = await db.Set<DocumentRecipient>().AsNoTracking()
            .Where(r => r.DocumentId == documentId && r.Status == DocumentRecipientStatus.Pending)
            .OrderBy(r => r.Order)
            .Select(r => new { r.Id, r.Address })
            .FirstOrDefaultAsync(ct);

        return new DocumentSignerEmailContext(head.Title, head.LinkId, head.Status, head.Email, head.DisplayName, head.OwnerAppUserId, next?.Id, next?.Address);
    }
}
