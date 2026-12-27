using System.Data;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-040-03: <see cref="IOrgAuditStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// Reads only; the one insert is a raw statement with the database clock (EC-040-6), like the member store.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class OrgAuditStore(IDbContextFactory<WaDbContext> factory) : IOrgAuditStore
{
    private const string InsertAudit =
        "INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) " +
        "VALUES (@org, @actor, NULL, @action, @etype, @eid, @ip, SYSUTCDATETIME(), @details)";

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrgAuditRow>> GetPageAsync(Guid orgId, OrgAuditFilter filter, (DateTime AtUtc, long Id)? after, int take, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var q = Filtered(db, orgId, filter);
        if (after is { } cursor)
        {
            var at = cursor.AtUtc;
            var id = cursor.Id;
            q = q.Where(a => a.AtUtc < at || (a.AtUtc == at && a.Id < id));
        }
        return await Rows(db, q).Take(take).ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<OrgAuditSnapshot> SnapshotAsync(Guid orgId, OrgAuditFilter filter, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var slug = await db.Set<Organization>().AsNoTracking().Where(o => o.Id == orgId).Select(o => o.Slug).FirstAsync(ct);
        var q = Filtered(db, orgId, filter);
        // Max id first, then count bounded by it: a row inserted in between is neither counted nor streamed.
        var maxId = await q.MaxAsync(a => (long?)a.Id, ct) ?? 0;
        var count = await q.Where(a => a.Id <= maxId).LongCountAsync(ct);
        return new OrgAuditSnapshot(slug, count, maxId);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<OrgAuditRow> StreamAsync(Guid orgId, OrgAuditFilter filter, long maxId, int take, [EnumeratorCancellation] CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var q = Rows(db, Filtered(db, orgId, filter).Where(a => a.Id <= maxId)).Take(take);
        await foreach (var row in q.AsAsyncEnumerable().WithCancellation(ct))
            yield return row;
    }

    /// <inheritdoc />
    public async Task WriteAsync(OrgAuditWrite entry, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        object[] parameters =
        [
            new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = entry.OrgId },
            new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = entry.ActorId },
            new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = entry.Action },
            new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = entry.EntityType },
            new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = (object?)entry.EntityId ?? DBNull.Value },
            new SqlParameter("@ip", SqlDbType.VarChar, OrgAuditEntry.HashMaxLength) { Value = (object?)entry.IpHash ?? DBNull.Value },
            new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = (object?)entry.DetailsJson ?? DBNull.Value },
        ];
        await db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);
    }

    // Filters the organization's rows on the entity itself, so every step composes. Actor email: the stored copy, else the acting user's email;
    // it compares with the database collation (case-insensitive) and the filter value is already lower-case.
    private static IQueryable<OrgAuditEntry> Filtered(WaDbContext db, Guid orgId, OrgAuditFilter filter)
    {
        var q = db.Set<OrgAuditEntry>().AsNoTracking().Where(a => a.OrganizationId == orgId);
        if (filter.ActorId is { } actorId) q = q.Where(a => a.ActorAppUserId == actorId);
        if (filter.ActorEmail is { } email)
            q = q.Where(a => a.ActorEmail == email || (a.ActorEmail == null && db.Set<AppUser>().Any(u => u.Id == a.ActorAppUserId && u.Email == email)));
        if (filter.ActionPrefix is { } prefix) q = q.Where(a => a.Action.StartsWith(prefix));
        if (filter.EntityType is { } type) q = q.Where(a => a.EntityType == type);
        if (filter.FromUtc is { } from) q = q.Where(a => a.AtUtc >= from);
        if (filter.ToUtcExclusive is { } to) q = q.Where(a => a.AtUtc < to);
        return q;
    }

    // Newest first, then the row shape; the actor's name and email come from correlated lookups.
    private static IQueryable<OrgAuditRow> Rows(WaDbContext db, IQueryable<OrgAuditEntry> q) =>
        q.OrderByDescending(a => a.AtUtc).ThenByDescending(a => a.Id).Select(a => new OrgAuditRow(
            a.Id, a.AtUtc, a.ActorAppUserId,
            db.Set<AppUser>().Where(u => u.Id == a.ActorAppUserId).Select(u => u.DisplayName).FirstOrDefault(),
            a.ActorEmail ?? db.Set<AppUser>().Where(u => u.Id == a.ActorAppUserId).Select(u => u.Email).FirstOrDefault(),
            a.Action, a.EntityType, a.EntityId, a.IpHash, a.DetailsJson));
}
