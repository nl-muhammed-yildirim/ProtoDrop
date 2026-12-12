using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Collections;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-025-01: <see cref="ICollectionStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class CollectionStore(IDbContextFactory<WaDbContext> factory) : ICollectionStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Collection>().AsNoTracking().AnyAsync(c => c.LinkId == linkId, ct);
    }

    /// <inheritdoc />
    public async Task AddAsync(Collection collection, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        db.Set<Collection>().Add(collection);
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task<Collection?> FindByLinkIdAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Collection>().AsNoTracking().FirstOrDefaultAsync(c => c.LinkId == linkId, ct);
    }

    /// <inheritdoc />
    /// <remarks>The row is read under UPDLOCK, ROWLOCK in one transaction, so concurrent re-opens serialise and the timer's conditional UPDATE re-checks after the lock.</remarks>
    public async Task<CollectionReopening?> ReopenAsync(Guid ownerId, Guid collectionId, DateTime? newDueAtUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var collection = await db.Set<Collection>()
            .FromSqlRaw("SELECT * FROM [Collection] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [OwnerAppUserId] = {1}", collectionId, ownerId)
            .FirstOrDefaultAsync(ct);
        if (collection is null)
        {
            await tx.RollbackAsync(ct);
            return null;
        }

        var from = collection.Status;
        if (CollectionLifecycle.CanReopen(from))
        {
            collection.Status = CollectionStatus.Open;
            collection.ClosedAtUtc = null;
            collection.DueAtUtc = newDueAtUtc;
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new CollectionReopening(from, collection.DueAtUtc);
    }
}
