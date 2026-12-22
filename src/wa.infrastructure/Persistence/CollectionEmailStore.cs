using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// F-COL-005: <see cref="ICollectionEmailStore"/> over <see cref="WaDbContext"/>; also feeds the collector new-submission email (FR-029-7). The per-transition (see CollectionStatusEmails.NotifiedJobKey) "already emailed" marker is a JobRun row
/// (the billing email-step precedent), so no schema change is needed. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class CollectionEmailStore(IDbContextFactory<WaDbContext> factory) : ICollectionEmailStore
{
    private const string InsertJobRun = "INSERT INTO [JobRun] ([JobKey], [RunAtUtc], [LockUntilUtc], [FinishedAtUtc]) VALUES ({0}, {1}, {2}, {2})";

    // The (JobKey, RunAtUtc) pair is the whole identity of a JobRun, so a fixed RunAtUtc makes a second mark collide on the PK.
    private static readonly DateTime MarkerRunAtUtc = DateTime.UnixEpoch;

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<CollectionEntryEmailContext?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);

        // Same rule as CollectionEntryZipSource: no DeletedAtUtc predicate.
        return await (
            from e in db.Set<CollectionEntry>().AsNoTracking()
            join c in db.Set<Collection>().AsNoTracking() on e.CollectionId equals c.Id
            join u in db.Set<AppUser>().AsNoTracking() on c.OwnerAppUserId equals u.Id
            where e.Id == entryId && e.CollectionId == collectionId
            select new CollectionEntryEmailContext(e.Id, e.SenderEmail, e.Status, c.Title, c.LinkId, u.Email))
            .FirstOrDefaultAsync(ct);
    }

    /// <inheritdoc />
    public async Task<CollectionSubmissionEmailContext?> GetSubmissionAsync(Guid collectionId, Guid entryId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);

        // Same rule as GetAsync: no DeletedAtUtc predicate.
        return await (
            from e in db.Set<CollectionEntry>().AsNoTracking()
            join c in db.Set<Collection>().AsNoTracking() on e.CollectionId equals c.Id
            join u in db.Set<AppUser>().AsNoTracking() on c.OwnerAppUserId equals u.Id
            where e.Id == entryId && e.CollectionId == collectionId
            select new CollectionSubmissionEmailContext(e.Id, e.SenderName, c.Title, c.OwnerAppUserId, u.Email))
            .FirstOrDefaultAsync(ct);
    }

    /// <inheritdoc />
    public async Task<bool> WasNotifiedAsync(string markerKey, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<JobRun>().AsNoTracking().AnyAsync(j => j.JobKey == markerKey, ct);
    }

    /// <inheritdoc />
    public async Task MarkNotifiedAsync(string markerKey, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync(InsertJobRun, [markerKey, MarkerRunAtUtc, nowUtc], ct);
        }
        catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
        {
            // Already marked: idempotent.
        }
    }
}
