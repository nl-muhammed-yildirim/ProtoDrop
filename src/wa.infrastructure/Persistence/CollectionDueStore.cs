using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Collections;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-028-01 (FR-028-1/6, TA-6.1): adapter for the f-expire collection-due sub-step. A fresh WaDbContext per call
/// (IDbContextFactory); US-028-03 adds the grace-over close. No schema change: reuses JobRun (JobKey "collection-due") and IX_Collection_Due.
/// </summary>
public sealed class CollectionDueStore : ICollectionDueStore
{
    private const string JobKey = "collection-due";

    private readonly IDbContextFactory<WaDbContext> _factory;

    /// <summary>Initializes a new instance of the <see cref="CollectionDueStore"/> class.</summary>
    /// <param name="factory">Factory that creates a short-lived database context per call.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
    public CollectionDueStore(IDbContextFactory<WaDbContext> factory) =>
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));

    /// <inheritdoc />
    public async Task<bool> TryClaimAsync(DateTime runWindowStartUtc, DateTime lockUntilUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO [JobRun] ([JobKey], [RunAtUtc], [LockUntilUtc]) VALUES ({0}, {1}, {2})",
                [JobKey, runWindowStartUtc, lockUntilUtc], ct);
            return true;
        }
        catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
        {
            // Duplicate PK_JobRun — another instance claimed this window (AC-028-5).
            return false;
        }
    }

    /// <summary>
    /// The due scan. Mirrors <c>CollectionLifecycle.IsPastDue</c> (EF cannot translate the call). Reads only Id (ordered by DueAtUtc)
    /// so it stays covered by IX_Collection_Due (Status, DueAtUtc); do not add other columns. Public static so tests run the exact query.
    /// </summary>
    /// <param name="collections">Collection query to filter, normally the untracked collection set.</param>
    /// <param name="nowUtc">Current UTC time; Open collections due at or before it are returned.</param>
    /// <returns>A query of the ids of Open collections whose due instant has been reached, oldest due first.</returns>
    public static IQueryable<Guid> PastDueQuery(IQueryable<Collection> collections, DateTime nowUtc) =>
        collections
            .Where(c => c.Status == CollectionStatus.Open && c.DueAtUtc != null && c.DueAtUtc <= nowUtc)
            .OrderBy(c => c.DueAtUtc)
            .Select(c => c.Id);

    /// <summary>
    /// The grace-over scan (US-028-03). Mirrors <c>CollectionLifecycle.IsGraceOver</c> (EF cannot translate the call); the grace is subtracted from now
    /// so the column stays bare and IX_Collection_Due (Status, DueAtUtc) covers it. Reads only Id; do not add other columns.
    /// </summary>
    /// <param name="collections">Collection query to filter, normally the untracked collection set.</param>
    /// <param name="nowUtc">Current UTC time; PastDue collections whose grace ended at or before it are returned.</param>
    /// <returns>A query of the ids of PastDue collections whose grace is over, oldest due first.</returns>
    public static IQueryable<Guid> GraceOverQuery(IQueryable<Collection> collections, DateTime nowUtc)
    {
        var dueCutoff = nowUtc - CollectionLifecycle.DueGrace;
        return collections
            .Where(c => c.Status == CollectionStatus.PastDue && c.DueAtUtc != null && c.DueAtUtc <= dueCutoff)
            .OrderBy(c => c.DueAtUtc)
            .Select(c => c.Id);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetGraceOverBatchAsync(DateTime nowUtc, int batchSize, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await GraceOverQuery(db.Set<Collection>().AsNoTracking(), nowUtc).Take(batchSize).ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<bool> TryCloseAsync(Guid collectionId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var dueCutoff = nowUtc - CollectionLifecycle.DueGrace;

        // Second guard (AC-028-5): status and ClosedAtUtc change in one atomic conditional UPDATE. Mirrors CollectionLifecycle.IsGraceOver.
        var updated = await db.Set<Collection>()
            .Where(c => c.Id == collectionId
                        && c.Status == CollectionStatus.PastDue
                        && c.DueAtUtc != null
                        && c.DueAtUtc <= dueCutoff)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, CollectionStatus.Closed)
                .SetProperty(c => c.ClosedAtUtc, (DateTime?)nowUtc), ct);
        return updated == 1;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetPastDueBatchAsync(DateTime nowUtc, int batchSize, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await PastDueQuery(db.Set<Collection>().AsNoTracking(), nowUtc).Take(batchSize).ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<bool> TryMarkPastDueAsync(Guid collectionId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);

        // Second guard (AC-028-5): a single conditional UPDATE is atomic. Mirrors CollectionLifecycle.IsPastDue.
        var updated = await db.Set<Collection>()
            .Where(c => c.Id == collectionId
                        && c.Status == CollectionStatus.Open
                        && c.DueAtUtc != null
                        && c.DueAtUtc <= nowUtc)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CollectionStatus.PastDue), ct);
        return updated == 1;
    }

    /// <inheritdoc />
    public async Task CompleteClaimAsync(DateTime runWindowStartUtc, DateTime finishedAtUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await db.Set<JobRun>()
            .Where(j => j.JobKey == JobKey && j.RunAtUtc == runWindowStartUtc)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.FinishedAtUtc, finishedAtUtc), ct);
    }
}
