using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Transfers;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-027-01: <see cref="ICollectionEntryStore"/> (US-027-03 adds the status change) over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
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
    public async Task<ListEntriesResult?> ListOwnedAsync(Guid ownerId, Guid collectionId, string? term, byte? status, int? afterRank, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var header = await db.Set<Collection>()
            .AsNoTracking()
            .Where(c => c.Id == collectionId && c.OwnerAppUserId == ownerId)
            .Select(c => new CollectionDashboardHeader(c.Id, c.Title, c.LinkId, c.Status, c.CreatedAtUtc, c.DueAtUtc, c.ClosedAtUtc))
            .FirstOrDefaultAsync(ct);
        if (header is null) return null;

        var counts = await db.Set<CollectionEntry>()
            .AsNoTracking()
            .Where(e => e.CollectionId == collectionId)
            .GroupBy(e => e.CollectionId)
            .Select(g => new { Total = g.Count(), Received = g.Count(e => e.Status == CollectionEntryStatus.Received) })
            .FirstOrDefaultAsync(ct);
        var total = counts?.Total ?? 0;
        var received = counts?.Received ?? 0;

        var entries = db.Set<CollectionEntry>()
            .AsNoTracking()
            .Where(e => e.CollectionId == collectionId)
            .Where(e => status == null || e.Status == status.Value);

        if (term is not null)
        {
            // US-027-04: ranked search. The CASE mirrors EntrySearch.Rank; matching is a literal (escaped) LIKE under the CI_AS collation.
            var ranked = await entries
                .Select(e => new
                {
                    Entry = e,
                    Rank = e.SenderEmail == term ? EntrySearch.RankExactEmail
                        : e.SenderName != null && e.SenderName.Contains(term) ? EntrySearch.RankName
                        : e.SenderEmail != null && e.SenderEmail.Contains(term) ? EntrySearch.RankEmail
                        : 0
                })
                .Where(x => x.Rank > 0)
                .Where(x => afterRank == null || x.Rank < afterRank.Value
                    || (x.Rank == afterRank.Value && (x.Entry.CreatedAtUtc < afterUtc!.Value
                        || (x.Entry.CreatedAtUtc == afterUtc.Value && x.Entry.Id < afterIdExcluded!.Value))))
                .OrderByDescending(x => x.Rank)
                .ThenByDescending(x => x.Entry.CreatedAtUtc)
                .ThenByDescending(x => x.Entry.Id)
                .Take(limit + 1)
                .Select(x => new { x.Rank, Row = new CollectionEntryRow(x.Entry.Id, x.Entry.SenderName, x.Entry.SenderEmail, x.Entry.FileCount, x.Entry.SizeBytes, x.Entry.Status, x.Entry.CreatedAtUtc) })
                .ToListAsync(ct);

            var searchNext = ranked.Count > limit
                ? SearchCursorCodec.Encode(term, ranked[limit - 1].Rank, ranked[limit - 1].Row.CreatedAtUtc, ranked[limit - 1].Row.Id)
                : null;
            return new ListEntriesResult(header, total, received, ranked.Take(limit).Select(x => x.Row).ToList(), searchNext);
        }

        var rows = await entries
            .Where(e => afterUtc == null || e.CreatedAtUtc < afterUtc.Value || (e.CreatedAtUtc == afterUtc.Value && e.Id < afterIdExcluded!.Value))
            .OrderByDescending(e => e.CreatedAtUtc)
            .ThenByDescending(e => e.Id)
            .Take(limit + 1)
            .Select(e => new CollectionEntryRow(e.Id, e.SenderName, e.SenderEmail, e.FileCount, e.SizeBytes, e.Status, e.CreatedAtUtc))
            .ToListAsync(ct);

        var nextCursor = rows.Count > limit ? CursorCodec.Encode(rows[limit - 1].CreatedAtUtc, rows[limit - 1].Id) : null;
        return new ListEntriesResult(header, total, received, rows.Take(limit).ToList(), nextCursor);
    }

    /// <inheritdoc />
    /// <remarks>US-027-03: owner check, then the entry row under UPDLOCK/ROWLOCK (BillingGraceStore idiom) so concurrent changes serialise and From is exact.</remarks>
    public async Task<EntryStatusChange?> SetStatusAsync(Guid ownerId, Guid collectionId, Guid entryId, byte to, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var owned = await db.Set<Collection>().AsNoTracking().AnyAsync(c => c.Id == collectionId && c.OwnerAppUserId == ownerId, ct);
        if (!owned) return null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var entry = await db.Set<CollectionEntry>()
            .FromSqlRaw("SELECT * FROM [CollectionEntry] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [CollectionId] = {1}", entryId, collectionId)
            .FirstOrDefaultAsync(ct);
        if (entry is null)
        {
            await tx.RollbackAsync(ct);
            return null;
        }

        var from = entry.Status;
        var decision = EntryStatusRules.Decide(from, to);
        if (decision == EntryStatusDecision.Apply)
        {
            entry.Status = to;
            if (to == CollectionEntryStatus.Done) entry.DoneAtUtc = nowUtc;
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new EntryStatusChange(from, decision);
    }
}
