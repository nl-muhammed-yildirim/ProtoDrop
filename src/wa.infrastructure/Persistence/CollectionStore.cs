using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.domain;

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
}
