using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Transfers;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-027-01: <see cref="ICollectionEntryStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class CollectionEntryStore(IDbContextFactory<WaDbContext> factory) : ICollectionEntryStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    /// <remarks>
    /// Header lookup carries the owner predicate (foreign and unknown ids are the same null), then a count and a keyset page
    /// with Take(limit + 1) for next-page detection (TransferStore.ListByOwnerAsync idiom).
    /// </remarks>
    public async Task<ListEntriesResult?> ListOwnedAsync(Guid ownerId, Guid collectionId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var header = await db.Set<Collection>()
            .AsNoTracking()
            .Where(c => c.Id == collectionId && c.OwnerAppUserId == ownerId)
            .Select(c => new CollectionDashboardHeader(c.Id, c.Title, c.LinkId, c.Status, c.DueAtUtc))
            .FirstOrDefaultAsync(ct);
        if (header is null) return null;

        var total = await db.Set<CollectionEntry>().AsNoTracking().CountAsync(e => e.CollectionId == collectionId, ct);

        var rows = await db.Set<CollectionEntry>()
            .AsNoTracking()
            .Where(e => e.CollectionId == collectionId)
            .Where(e => afterUtc == null || e.CreatedAtUtc < afterUtc.Value || (e.CreatedAtUtc == afterUtc.Value && e.Id < afterIdExcluded!.Value))
            .OrderByDescending(e => e.CreatedAtUtc)
            .ThenByDescending(e => e.Id)
            .Take(limit + 1)
            .Select(e => new CollectionEntryRow(e.Id, e.SenderName, e.SenderEmail, e.FileCount, e.SizeBytes, e.Status, e.CreatedAtUtc))
            .ToListAsync(ct);

        var nextCursor = rows.Count > limit ? CursorCodec.Encode(rows[limit - 1].CreatedAtUtc, rows[limit - 1].Id) : null;
        return new ListEntriesResult(header, total, rows.Take(limit).ToList(), nextCursor);
    }
}
