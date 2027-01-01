using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Scim;
using wa.domain;
using wa.domain.Scim;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-039-01 (D-49 to D-55): <see cref="IScimUserStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// Every query is scoped by the organization id. Every write is one transaction that also writes its <c>scim.user_synced</c> org audit row
/// (actor <c>scim:{slug}</c>, database clock). Lock order (D13): the AppUser row first, then the ScimUser row, and every decision uses values read under those locks.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class ScimUserStore(IDbContextFactory<WaDbContext> factory) : IScimUserStore
{
    private const string InsertAudit =
        "INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) " +
        "VALUES (@org, NULL, @email, @action, @etype, @eid, NULL, SYSUTCDATETIME(), @details)";

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<ScimUserResource?> GetAsync(Guid orgId, Guid id, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var row = await db.Set<ScimUser>().AsNoTracking().FirstOrDefaultAsync(s => s.OrganizationId == orgId && s.Id == id, ct);
        return row is null ? null : ToResource(row);
    }

    /// <inheritdoc />
    public async Task<ScimUserPage> ListAsync(Guid orgId, ScimUserFilter? filter, int startIndex, int count, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var query = db.Set<ScimUser>().AsNoTracking().Where(s => s.OrganizationId == orgId);
        if (filter is not null)
        {
            var value = filter.Value;
            query = filter.ByExternalId ? query.Where(s => s.ExternalId == value) : query.Where(s => s.UserName == value);
        }

        var total = await query.CountAsync(ct);
        var rows = count == 0
            ? []
            : await query.OrderBy(s => s.CreatedAtUtc).ThenBy(s => s.Id).Skip(startIndex - 1).Take(count).ToListAsync(ct);
        return new ScimUserPage(total, startIndex, rows.Select(ToResource).ToList());
    }

    /// <inheritdoc />
    public async Task<int> CountProvisionedAsync(Guid orgId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<ScimUser>().CountAsync(u => u.OrganizationId == orgId && u.Active && u.AppUserId != null, ct);
    }

    /// <inheritdoc />
    public async Task<ScimCreateResult> CreateAsync(ScimCreate request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await TryCreateAsync(request, ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // A lost race on UQ_AppUser_Email or UQ_ScimUser_Org_UserName: retry once from the top, then report the conflict.
                if (attempt >= 1) throw ScimRequestException.Conflict();
            }
        }
    }

    /// <inheritdoc />
    public async Task<ScimUpdateResult> UpdateAsync(ScimUpdate request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return await UpdateCoreAsync(request, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            throw ScimRequestException.Conflict();
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid orgId, string orgSlug, Guid id, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await LockAsync(db, orgId, id, ct);
        if (locked is null) return false;

        var (su, user) = locked.Value;
        if (user is { DeletedAtUtc: null }) await DeactivateAccountAsync(db, orgId, su.Ownership, user, nowUtc, ct);
        db.Set<ScimUser>().Remove(su);
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, orgSlug, su.Id, ScimProtocol.ActionDeleted, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<ScimCreateResult> TryCreateAsync(ScimCreate request, CancellationToken ct)
    {
        var w = request.Write;
        var orgId = request.OrgId;
        var now = request.NowUtc;
        var email = w.UserName.Trim().ToLowerInvariant();
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // (a) D1: the organization already has this userName.
        if (await db.Set<ScimUser>().AnyAsync(s => s.OrganizationId == orgId && s.UserName == w.UserName, ct)) throw ScimRequestException.Conflict();

        var user = await db.Set<AppUser>()
            .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Email] = {0}", email)
            .FirstOrDefaultAsync(ct);

        // A userName rename leaves the account behind under its old email: a second resource for the same account in this organization is a uniqueness conflict.
        if (user is not null && await db.Set<ScimUser>().AnyAsync(s => s.OrganizationId == orgId && s.AppUserId == user.Id, ct)) throw ScimRequestException.Conflict();

        var scim = new ScimUser
        {
            Id = Guid.NewGuid(),
            OrganizationId = orgId,
            UserName = w.UserName,
            ExternalId = w.ExternalId,
            DisplayName = w.DisplayName,
            GivenName = w.GivenName,
            FamilyName = w.FamilyName,
            WorkEmail = w.WorkEmail,
            Active = w.Active,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        if (user is null)
        {
            // (b) a new account, owned by this organization's SCIM.
            var defaultCode = Plan.DefaultCode;
            var planId = await db.Set<Plan>().AsNoTracking().Where(p => p.Code == defaultCode).Select(p => p.Id).FirstAsync(ct);
            user = new AppUser
            {
                Id = Guid.NewGuid(),
                Email = email,
                EmailConfirmed = false,
                DisplayName = DisplayNameOf(w, email),
                PasswordHash = null,
                PlanId = planId,
                Theme = "system",
                CreatedAtUtc = now,
                PrimaryOrgId = orgId,
                ProvisioningSource = ProvisioningSource.Scim,
            };
            db.Set<AppUser>().Add(user);
            var member = new OrgMember { OrganizationId = orgId, AppUserId = user.Id, Role = OrgMemberRole.Member, JoinedAtUtc = now };
            db.Set<OrgMember>().Add(member);
            scim.AppUserId = user.Id;
            scim.Ownership = ScimOwnership.Created;
            if (!w.Active) SetDeprovisioned(user, member, now);
        }
        else if (user is { ProvisioningSource: ProvisioningSource.Scim, DeletedAtUtc: null } && user.PrimaryOrgId == orgId)
        {
            // (c) revive (AC-039-5, D-53): this organization's SCIM created the account earlier. A claimed account has a NULL source and never matches.
            var member = await LockMemberAsync(db, orgId, user.Id, ct);
            if (member is null)
            {
                member = new OrgMember { OrganizationId = orgId, AppUserId = user.Id, Role = OrgMemberRole.Member, JoinedAtUtc = now };
                db.Set<OrgMember>().Add(member);
            }

            user.DeprovisionedAtUtc = null;
            member.LeftAtUtc = null;
            scim.AppUserId = user.Id;
            scim.Ownership = ScimOwnership.Created;
            if (!w.Active) SetDeprovisioned(user, member, now);
        }
        else if (user.DeletedAtUtc is null && await db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == orgId && m.AppUserId == user.Id && m.LeftAtUtc == null, ct))
        {
            // (d) an active member of this organization (it consented through an invite): link the resource, touch nothing.
            scim.AppUserId = user.Id;
            scim.Ownership = ScimOwnership.Linked;
        }
        else
        {
            // (e) D-50: a foreign, erased or departed account. Store the resource only; the response looks the same as (b).
            scim.AppUserId = null;
            scim.Ownership = ScimOwnership.Pending;
        }

        db.Set<ScimUser>().Add(scim);
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, request.OrgSlug, scim.Id, ScimProtocol.ActionCreated, ct);
        await tx.CommitAsync(ct);
        return new ScimCreateResult(ToResource(scim), ScimProtocol.ActionCreated);
    }

    private async Task<ScimUpdateResult> UpdateCoreAsync(ScimUpdate request, CancellationToken ct)
    {
        var orgId = request.OrgId;
        var now = request.NowUtc;
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await LockAsync(db, orgId, request.Id, ct);
        if (locked is null) return new ScimUpdateResult(null, false, null);

        var (su, user) = locked.Value;
        var cur = new ScimUserWrite(su.UserName, su.ExternalId, su.DisplayName, su.GivenName, su.FamilyName, su.WorkEmail, su.Active);
        var next = request.Apply(cur);
        next.EnsureValid();
        if (next == cur) return new ScimUpdateResult(ToResource(su), false, null);

        if (!string.Equals(next.UserName, cur.UserName, StringComparison.Ordinal)
            && await db.Set<ScimUser>().AnyAsync(s => s.OrganizationId == orgId && s.Id != su.Id && s.UserName == next.UserName, ct))
            throw ScimRequestException.Conflict();

        var action = cur.Active == next.Active ? ScimProtocol.ActionUpdated : next.Active ? ScimProtocol.ActionReactivated : ScimProtocol.ActionDeactivated;
        if (user is { DeletedAtUtc: null } && su.Ownership != ScimOwnership.Pending)
        {
            if (su.Ownership == ScimOwnership.Created && NamesChanged(cur, next) && DisplayNameOfOrNull(next) is { } display) user.DisplayName = display;
            if (cur.Active && !next.Active) await DeactivateAccountAsync(db, orgId, su.Ownership, user, now, ct);
            else if (!cur.Active && next.Active) await ReactivateAccountAsync(db, orgId, su.Ownership, user, now, ct);
        }

        su.UserName = next.UserName;
        su.ExternalId = next.ExternalId;
        su.DisplayName = next.DisplayName;
        su.GivenName = next.GivenName;
        su.FamilyName = next.FamilyName;
        su.WorkEmail = next.WorkEmail;
        su.Active = next.Active;
        su.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, request.OrgSlug, su.Id, action, ct);
        await tx.CommitAsync(ct);
        return new ScimUpdateResult(ToResource(su), true, action);
    }

    // D13: read the resource without a lock to learn its account, lock the AppUser row, then lock the ScimUser row and take ownership and
    // account from that second read. When the account changed in between, start again once. The resource is always scoped by the organization.
    private static async Task<(ScimUser Scim, AppUser? User)?> LockAsync(WaDbContext db, Guid orgId, Guid id, CancellationToken ct)
    {
        var probe = await db.Set<ScimUser>().AsNoTracking().Where(s => s.OrganizationId == orgId && s.Id == id).Select(s => new { s.AppUserId }).FirstOrDefaultAsync(ct);
        for (var pass = 0; probe is not null; pass++)
        {
            AppUser? user = null;
            if (probe.AppUserId is { } userId)
            {
                user = await db.Set<AppUser>()
                    .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", userId)
                    .FirstOrDefaultAsync(ct);
            }

            var su = await db.Set<ScimUser>()
                .FromSqlRaw("SELECT * FROM [ScimUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [OrganizationId] = {1}", id, orgId)
                .FirstOrDefaultAsync(ct);
            if (su is null) return null;
            if (su.AppUserId == probe.AppUserId) return (su, user);
            if (pass >= 1) throw ScimRequestException.Conflict();

            db.ChangeTracker.Clear();
            probe = new { su.AppUserId };
        }

        return null;
    }

    private static Task<OrgMember?> LockMemberAsync(WaDbContext db, Guid orgId, Guid userId, CancellationToken ct) =>
        db.Set<OrgMember>()
            .FromSqlRaw("SELECT * FROM [OrgMember] WITH (UPDLOCK, ROWLOCK) WHERE [OrganizationId] = {0} AND [AppUserId] = {1}", orgId, userId)
            .FirstOrDefaultAsync(ct);

    // D-52 A: Created = full deprovision and session end; Linked = only this organization's membership and SSO link end. Idempotent.
    private static async Task DeactivateAccountAsync(WaDbContext db, Guid orgId, byte ownership, AppUser user, DateTime now, CancellationToken ct)
    {
        if (ownership == ScimOwnership.Pending) return;

        // Owner decision: keep the last active OrgAdmin. All active admin rows are locked in one statement (so two deactivations serialise
        // without a lock-order deadlock) and counted inside this transaction, before anything is changed.
        var admins = await db.Set<OrgMember>()
            .FromSqlRaw("SELECT * FROM [OrgMember] WITH (UPDLOCK, ROWLOCK) WHERE [OrganizationId] = {0} AND [Role] = {1} AND [LeftAtUtc] IS NULL", orgId, OrgMemberRole.OrgAdmin)
            .ToListAsync(ct);
        var member = admins.FirstOrDefault(m => m.AppUserId == user.Id) ?? await LockMemberAsync(db, orgId, user.Id, ct);
        if (member is { LeftAtUtc: null } && OrgMemberRules.WouldLeaveNoAdmin(admins.Count, member.Role, null)) throw ScimRequestException.LastAdmin();

        if (ownership == ScimOwnership.Created)
        {
            if (user.DeprovisionedAtUtc is null)
            {
                user.DeprovisionedAtUtc = now;
                user.SessionsValidAfterUtc = now;
            }
        }
        else if (member is { LeftAtUtc: null })
        {
            // T-039-01 fix round 4 (owner decision): a linked account's sessions end too, in this same transaction (only when this org's membership was still active).
            user.SessionsValidAfterUtc = now;
        }

        if (member is { LeftAtUtc: null }) member.LeftAtUtc = now;

        // Open invites for this address end in the same transaction (as OrgMemberStore.RemoveAsync does).
        var open = await db.Set<AuthToken>()
            .Where(t => t.Purpose == AuthToken.OrgInvitePurpose && t.OrganizationId == orgId && t.Email == user.Email && t.RedeemedAtUtc == null)
            .ToListAsync(ct);
        foreach (var token in open) token.RedeemedAtUtc = now;
        var prefix = orgId.ToString("n") + ":";
        if (user.ExternalId is not null && user.ExternalId.StartsWith(prefix, StringComparison.Ordinal)) user.ExternalId = null;
    }

    private static async Task ReactivateAccountAsync(WaDbContext db, Guid orgId, byte ownership, AppUser user, DateTime now, CancellationToken ct)
    {
        var member = await LockMemberAsync(db, orgId, user.Id, ct);
        if (ownership == ScimOwnership.Created) user.DeprovisionedAtUtc = null;
        if (member is null)
            db.Set<OrgMember>().Add(new OrgMember { OrganizationId = orgId, AppUserId = user.Id, Role = OrgMemberRole.Member, JoinedAtUtc = now });
        else
            member.LeftAtUtc = null;
    }

    private static void SetDeprovisioned(AppUser user, OrgMember member, DateTime now)
    {
        user.DeprovisionedAtUtc = now;
        user.SessionsValidAfterUtc = now;
        member.LeftAtUtc = now;
    }

    private static bool NamesChanged(ScimUserWrite a, ScimUserWrite b) =>
        !string.Equals(a.DisplayName, b.DisplayName, StringComparison.Ordinal)
        || !string.Equals(a.GivenName, b.GivenName, StringComparison.Ordinal)
        || !string.Equals(a.FamilyName, b.FamilyName, StringComparison.Ordinal);

    private static string? DisplayNameOfOrNull(ScimUserWrite w)
    {
        var name = !string.IsNullOrWhiteSpace(w.DisplayName) ? w.DisplayName.Trim() : $"{w.GivenName} {w.FamilyName}".Trim();
        return name.Length == 0 ? null : Clip(name);
    }

    private static string DisplayNameOf(ScimUserWrite w, string email) =>
        DisplayNameOfOrNull(w) ?? Clip(email.Split('@')[0]);

    // AppUser.DisplayName is NVARCHAR(100), the same width UpdateProfileHandler enforces.
    private static string Clip(string s) => s.Length > 100 ? s[..100] : s;

    private static ScimUserResource ToResource(ScimUser s) =>
        new(s.Id, s.UserName, s.ExternalId, s.DisplayName, s.GivenName, s.FamilyName, s.WorkEmail, s.Active, s.CreatedAtUtc, s.UpdatedAtUtc);

    private static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException is SqlException { Number: 2627 or 2601 };

    private static Task<int> WriteAuditAsync(WaDbContext db, Guid orgId, string orgSlug, Guid scimId, string action, CancellationToken ct)
    {
        object[] parameters =
        [
            new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = orgId },
            new SqlParameter("@email", SqlDbType.VarChar, OrgAuditEntry.ActorEmailMaxLength) { Value = "scim:" + orgSlug },
            new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = OrgAuditEntry.ScimUserSyncedAction },
            new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = OrgAuditEntry.ScimUserEntityType },
            new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = scimId },
            new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = JsonSerializer.Serialize(new { action }) },
        ];
        return db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);
    }
}
