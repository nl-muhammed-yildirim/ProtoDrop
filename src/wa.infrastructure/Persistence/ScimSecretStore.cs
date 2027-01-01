using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-039-03 (FR-039-2): <see cref="IScimSecretStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// Only SHA-256 hashes are stored (owner decision 2026-12-31). Every admin write holds the organization row under UPDLOCK and writes its
/// <c>scim.secret_changed</c> audit row in the same transaction; the audit details never hold the secret or a hash.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class ScimSecretStore(IDbContextFactory<WaDbContext> factory) : IScimSecretStore
{
    private const string InsertAudit =
        "INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) " +
        "VALUES (@org, @actor, NULL, @action, @etype, @eid, @ip, SYSUTCDATETIME(), @details)";

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<ScimSecretState?> GetAsync(Guid orgId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var o = await db.Set<Organization>().AsNoTracking().Where(x => x.Id == orgId).FirstOrDefaultAsync(ct);
        if (o is null) return null;
        var provisioned = await db.Set<wa.domain.Scim.ScimUser>().CountAsync(u => u.OrganizationId == orgId && u.Active && u.AppUserId != null, ct);
        var groupCount = await db.Set<wa.domain.Scim.ScimGroup>().CountAsync(g => g.OrganizationId == orgId, ct);
        var groups = await db.Set<wa.domain.Scim.ScimGroup>().AsNoTracking()
            .Where(g => g.OrganizationId == orgId)
            .OrderBy(g => g.Name)
            .Take(wa.domain.Scim.ScimProtocol.MaxCount)
            .Select(g => new ScimGroupSummary(g.Name, db.Set<wa.domain.Scim.ScimGroupMember>().Count(m => m.ScimGroupId == g.Id)))
            .ToListAsync(ct);
        return ToState(o) with { ProvisionedUsers = provisioned, ProvisionedGroups = groupCount, Groups = groups };
    }

    /// <inheritdoc />
    public async Task<ScimSecretState?> FindBySlugAsync(string orgSlug, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var o = await db.Set<Organization>().AsNoTracking().Where(x => x.Slug == orgSlug).FirstOrDefaultAsync(ct);
        return o is null ? null : ToState(o);
    }

    /// <inheritdoc />
    public async Task<ScimSecretChange> RotateAsync(Guid orgId, byte[] newHash, DateTime previousExpiresAtUtc, Guid actorId, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var org = await LockAsync(db, orgId, ct) ?? throw new OrgNotFoundException();
        var change = org.ScimSecretHash is null ? ScimSecretChange.Generated : ScimSecretChange.Rotated;
        if (change == ScimSecretChange.Rotated)
        {
            org.ScimPreviousSecretHash = org.ScimSecretHash;
            org.ScimPreviousSecretExpiresAtUtc = DateTime.SpecifyKind(previousExpiresAtUtc, DateTimeKind.Unspecified);
        }
        else
        {
            org.ScimPreviousSecretHash = null;
            org.ScimPreviousSecretExpiresAtUtc = null;
            // A fresh secret has no history: the times of the revoked one would show a false stale chip or rejected hint.
            org.ScimLastSyncAtUtc = null;
            org.ScimLastRejectedAtUtc = null;
        }

        org.ScimSecretHash = newHash;
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, actorId, ipHash, change, ct);
        await tx.CommitAsync(ct);
        return change;
    }

    /// <inheritdoc />
    public async Task<bool> RevokeAsync(Guid orgId, bool previousOnly, DateTime nowUtc, Guid actorId, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var org = await LockAsync(db, orgId, ct);
        if (org is null) return false; // rolled back on dispose
        ScimSecretChange change;
        if (previousOnly)
        {
            if (org.ScimPreviousSecretHash is null || org.ScimPreviousSecretExpiresAtUtc is not { } exp || exp <= nowUtc) return false;
            org.ScimPreviousSecretHash = null;
            org.ScimPreviousSecretExpiresAtUtc = null;
            change = ScimSecretChange.PreviousRevoked;
        }
        else
        {
            if (org.ScimSecretHash is null) return false;
            org.ScimSecretHash = null;
            org.ScimPreviousSecretHash = null;
            org.ScimPreviousSecretExpiresAtUtc = null;
            change = ScimSecretChange.Revoked;
        }

        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, actorId, ipHash, change, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <inheritdoc />
    public async Task MarkSyncedAsync(Guid orgId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var org = await db.Set<Organization>().FirstOrDefaultAsync(o => o.Id == orgId, ct);
        if (org is null) return;
        org.ScimLastSyncAtUtc = DateTime.SpecifyKind(nowUtc, DateTimeKind.Unspecified);
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task MarkRejectedAsync(Guid orgId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var org = await db.Set<Organization>().FirstOrDefaultAsync(o => o.Id == orgId, ct);
        if (org is null) return;
        org.ScimLastRejectedAtUtc = DateTime.SpecifyKind(nowUtc, DateTimeKind.Unspecified);
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ScimSyncAge>> ListSyncAgesAsync(CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Organization>().AsNoTracking()
            .Where(o => o.ScimSecretHash != null && o.ScimLastSyncAtUtc != null)
            .Select(o => new ScimSyncAge(o.Slug, o.ScimLastSyncAtUtc!.Value))
            .ToListAsync(ct);
    }

    private static ScimSecretState ToState(Organization o) =>
        new(o.Id, o.Slug, o.ScimSecretHash, o.ScimPreviousSecretHash, o.ScimPreviousSecretExpiresAtUtc, o.ScimLastSyncAtUtc, o.ScimLastRejectedAtUtc);

    private static Task<Organization?> LockAsync(WaDbContext db, Guid orgId, CancellationToken ct) =>
        db.Set<Organization>()
            .FromSqlRaw("SELECT * FROM [Organization] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {0}", orgId)
            .FirstOrDefaultAsync(ct);

    private static async Task WriteAuditAsync(WaDbContext db, Guid orgId, Guid actorId, string? ipHash, ScimSecretChange change, CancellationToken ct)
    {
        var wire = change switch
        {
            ScimSecretChange.Generated => "generated",
            ScimSecretChange.Rotated => "rotated",
            ScimSecretChange.Revoked => "revoked",
            _ => "previous_revoked",
        };
        object[] parameters =
        [
            new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = orgId },
            new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = actorId },
            new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = OrgAuditEntry.ScimSecretChangedAction },
            new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = OrgAuditEntry.OrganizationEntityType },
            new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = orgId },
            new SqlParameter("@ip", SqlDbType.VarChar, OrgAuditEntry.HashMaxLength) { Value = (object?)ipHash ?? DBNull.Value },
            new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = JsonSerializer.Serialize(new { change = wire }) },
        ];
        await db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);
    }
}
