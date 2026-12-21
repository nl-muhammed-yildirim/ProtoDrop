using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Collections;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-026-01: <see cref="ISubmissionStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class SubmissionStore(IDbContextFactory<WaDbContext> factory) : ISubmissionStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<SubmissionTarget?> FindTargetAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // No DeletedAtUtc predicate: a deleted owner's link keeps working, only the name is withheld (AC-068-3.3).
        var row = await db.Set<Collection>().AsNoTracking()
            .Where(c => c.LinkId == linkId)
            .Join(db.Set<AppUser>().AsNoTracking(), c => c.OwnerAppUserId, u => u.Id,
                (c, u) => new { Collection = c, u.DisplayName, u.Email, Deleted = u.DeletedAtUtc != null })
            .FirstOrDefaultAsync(ct);
        return row is null ? null : new SubmissionTarget(row.Collection, PublicCollectorName.Resolve(row.DisplayName, row.Email, row.Deleted));
    }

    /// <inheritdoc />
    public async Task<int> CountEntriesAsync(Guid collectionId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<CollectionEntry>().CountAsync(e => e.CollectionId == collectionId, ct);
    }

    /// <inheritdoc />
    public async Task<bool> SaveEntryAsync(CollectionEntry entry, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, int maxEntries, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // D-37: the collection row under UPDLOCK serialises finalizes of one collection, so two cannot both take the last slot.
        await db.Set<Collection>()
            .FromSqlRaw("SELECT * FROM [Collection] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", entry.CollectionId)
            .AsNoTracking()
            .FirstOrDefaultAsync(ct);
        var count = await db.Set<CollectionEntry>().CountAsync(e => e.CollectionId == entry.CollectionId, ct);
        if (count >= maxEntries)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        db.Set<CollectionEntry>().Add(entry);
        foreach (var br in blobRefs)
            db.Set<BlobRef>().Add(br);
        foreach (var fi in fileItems)
            db.Set<FileItem>().Add(fi);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
