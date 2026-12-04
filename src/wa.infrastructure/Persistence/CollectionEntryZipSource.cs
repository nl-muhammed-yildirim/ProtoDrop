using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-027-02: <see cref="ICollectionEntryZipSource"/> over <see cref="WaDbContext"/>, shared by the API handler and the f-zip entry trigger.
/// Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class CollectionEntryZipSource(IDbContextFactory<WaDbContext> factory) : ICollectionEntryZipSource
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<EntryZipSource?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);

        var ownerId = await db.Set<CollectionEntry>().AsNoTracking()
            .Where(e => e.Id == entryId && e.CollectionId == collectionId)
            .Join(db.Set<Collection>().AsNoTracking(), e => e.CollectionId, c => c.Id, (e, c) => (Guid?)c.OwnerAppUserId)
            .FirstOrDefaultAsync(ct);
        if (ownerId is null) return null;

        // Same rule as UserPlanStore (EC-020-3): no DeletedAtUtc predicate.
        var planCode = await db.Set<AppUser>().AsNoTracking()
            .Where(u => u.Id == ownerId.Value)
            .Join(db.Set<Plan>().AsNoTracking(), u => u.PlanId, p => p.Id, (u, p) => p.Code)
            .FirstOrDefaultAsync(ct);

        var files = await db.Set<FileItem>().AsNoTracking()
            .Where(f => f.CollectionEntryId == entryId)
            .OrderBy(f => f.SortOrder)
            .Select(f => new PublicFileItem(f.Id, f.OriginalName, f.SizeBytes))
            .ToListAsync(ct);

        return new EntryZipSource(ownerId.Value, planCode, files);
    }
}
