using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Documents;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.infrastructure.Persistence;

/// <summary>T-033-01-02 (EC-033-3): reads the expiry markers that the retention job leaves in JobRun. Read-only. A fresh WaDbContext per call.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class DocumentExpirySource(IDbContextFactory<WaDbContext> factory) : IDocumentExpirySource
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<bool> IsExpiredForOwnerAsync(Guid documentId, Guid ownerId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var key = DocumentRetention.OwnerExpiredKey(documentId, ownerId);
        return await db.Set<JobRun>().AsNoTracking().AnyAsync(j => j.JobKey == key, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> FindExpiredByLinkAsync(string linkId, CancellationToken ct)
    {
        if (linkId.Length != LinkId.Length) return [];

        await using var db = await _factory.CreateDbContextAsync(ct);
        var prefix = DocumentRetention.LinkExpiredKeyPrefix(linkId);
        var keys = await db.Set<JobRun>().AsNoTracking()
            .Where(j => j.JobKey.StartsWith(prefix))
            .Select(j => j.JobKey)
            .ToListAsync(ct);

        var ids = new List<Guid>(keys.Count);
        foreach (var key in keys)
        {
            if (Guid.TryParseExact(key.AsSpan(prefix.Length), "N", out var id)) ids.Add(id);
        }

        return ids;
    }
}
