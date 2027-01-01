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

    private const string AttachSql =
        "UPDATE dbo.ScimUser WITH (UPDLOCK, ROWLOCK) SET AppUserId = {0}, Ownership = {1} " +
        "WHERE OrganizationId = {2} AND AppUserId IS NULL AND Ownership = {3} " +
        "AND EXISTS (SELECT 1 FROM dbo.OrgMember m WHERE m.OrganizationId = {2} AND m.AppUserId = {0} AND m.LeftAtUtc IS NULL) " +
        "AND NOT EXISTS (SELECT 1 FROM dbo.ScimUser o WHERE o.OrganizationId = {2} AND o.AppUserId = {0}) ";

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

        var (su, user, _) = locked.Value;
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
            // (d) an active member of this organization (it consented through an invite): attach the resource. An inactive resource also ends
            // the membership in the same transaction; the last active OrgAdmin gets 409 and nothing is written.
            scim.AppUserId = user.Id;
            scim.Ownership = ScimOwnership.Linked;
            // Owner decision: an inactive resource ends the membership at once. The last-admin check throws before anything is written.
            if (!w.Active) await DeactivateAccountAsync(db, orgId, scim.Ownership, user, now, ct);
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
        var locked = await LockAsync(db, orgId, request.Id, ct, stored => request.Apply(WriteOf(stored)).UserName);
        if (locked is null) return new ScimUpdateResult(null, false, null);

        var (su, user, attached) = locked.Value;
        var cur = WriteOf(su);
        var next = request.Apply(cur);
        next.EnsureValid();
        // A resource that stays inactive while its account is still a member (attached by this request, or left over) has to end the membership,
        // even when no stored value changes.
        var stillMember = !next.Active && su.Ownership != ScimOwnership.Pending && user is { DeletedAtUtc: null }
            && await db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == orgId && m.AppUserId == user.Id && m.LeftAtUtc == null, ct);
        if (next == cur && !stillMember)
        {
            if (attached) await tx.CommitAsync(ct);
            return new ScimUpdateResult(ToResource(su), false, null);
        }

        if (!string.Equals(next.UserName, cur.UserName, StringComparison.Ordinal)
            && await db.Set<ScimUser>().AnyAsync(s => s.OrganizationId == orgId && s.Id != su.Id && s.UserName == next.UserName, ct))
            throw ScimRequestException.Conflict();

        var deactivate = !next.Active && (cur.Active || stillMember);
        var action = deactivate ? ScimProtocol.ActionDeactivated : cur.Active == next.Active ? ScimProtocol.ActionUpdated : ScimProtocol.ActionReactivated;
        if (user is { DeletedAtUtc: null } && su.Ownership != ScimOwnership.Pending)
        {
            if (su.Ownership == ScimOwnership.Created && NamesChanged(cur, next) && DisplayNameOfOrNull(next) is { } display) user.DisplayName = display;
            if (deactivate) await DeactivateAccountAsync(db, orgId, su.Ownership, user, now, ct);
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

    /// <summary>
    /// Attach rule for pending resources: the organization's Pending row whose userName is the account's address becomes Linked when that
    /// account is an active member of the organization. Neither the account nor the membership is changed. The caller holds the AppUser row
    /// lock inside its own transaction (D13: AppUser first, then ScimUser).
    /// </summary>
    private static Task<int> AttachPendingAsync(WaDbContext db, Guid orgId, Guid userId, string email, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync(AttachSql + "AND UserName = {4}", [userId, ScimOwnership.Linked, orgId, ScimOwnership.Pending, email], ct);

    // Same rule for one known resource: used when the request renames it, so the stored userName does not yet hold the address.
    // The userName the caller read is part of the condition: a concurrent rename must not link the renamed row to the old address's account.
    private static Task<int> AttachRowAsync(WaDbContext db, Guid orgId, Guid userId, Guid scimId, string expectedUserName, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync(AttachSql + "AND Id = {4} AND UserName = {5}", [userId, ScimOwnership.Linked, orgId, ScimOwnership.Pending, scimId, expectedUserName], ct);

    /// <summary>
    /// Owner decision: an inactive SCIM resource whose account joins or re-joins the organization ends that membership at once. Attaches a
    /// pending resource first, then runs the deactivate path and writes the <c>scim.user_synced</c> audit row (<c>deactivated</c>). The caller
    /// holds the AppUser row lock inside its own transaction (D13) and has saved the membership. The last active OrgAdmin is kept.
    /// </summary>
    /// <param name="db">Context with the caller's open transaction.</param>
    /// <param name="orgId">Organization that was joined.</param>
    /// <param name="user">Tracked, locked account.</param>
    /// <param name="nowUtc">Time of the change.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The id of the resource whose deactivation ended the membership; null when nothing was ended.</returns>
    internal static async Task<Guid?> ApplyToJoinedMemberAsync(WaDbContext db, Guid orgId, AppUser user, DateTime nowUtc, CancellationToken ct)
    {
        var attached = await AttachPendingAsync(db, orgId, user.Id, user.Email, ct);
        var su = await db.Set<ScimUser>()
            .FromSqlRaw("SELECT * FROM [ScimUser] WITH (UPDLOCK, ROWLOCK) WHERE [OrganizationId] = {0} AND [AppUserId] = {1}", orgId, user.Id)
            .FirstOrDefaultAsync(ct);
        if (su is null || su.Active) return null;
        if (!await db.Set<OrgMember>().AnyAsync(m => m.OrganizationId == orgId && m.AppUserId == user.Id && m.LeftAtUtc == null, ct))
        {
            // An offboarded person linked SSO again: the organization's external id does not come back.
            ClearExternalId(orgId, user);
            await db.SaveChangesAsync(ct);
            return null;
        }

        try
        {
            await DeactivateAccountAsync(db, orgId, su.Ownership, user, nowUtc, ct);
        }
        catch (ScimRequestException)
        {
            // Last active OrgAdmin: the sign-in goes through. A resource attached here goes back to pending, so the next SCIM write reports the refusal.
            if (attached > 0)
            {
                su.AppUserId = null;
                su.Ownership = ScimOwnership.Pending;
                await db.SaveChangesAsync(ct);
            }

            return null;
        }

        await db.SaveChangesAsync(ct);
        var slug = await db.Set<Organization>().AsNoTracking().Where(o => o.Id == orgId).Select(o => o.Slug).FirstAsync(ct);
        await WriteAuditAsync(db, orgId, slug, su.Id, ScimProtocol.ActionDeactivated, ct);
        return su.Id;
    }

    private static ScimUserWrite WriteOf(ScimUser s) =>
        new(s.UserName, s.ExternalId, s.DisplayName, s.GivenName, s.FamilyName, s.WorkEmail, s.Active);

    // D13: read the resource without a lock to learn its account, lock the AppUser row, then lock the ScimUser row and take ownership and
    // account from that second read. When the account changed in between, start again once. The resource is always scoped by the organization.
    // A pending resource is first attached when its person is already an active member, so the caller's decision sees the linked row.
    // An update passes incomingUserName: the address the resource will have after the request is tried first, then the stored one.
    private static async Task<(ScimUser Scim, AppUser? User, bool Attached)?> LockAsync(WaDbContext db, Guid orgId, Guid id, CancellationToken ct, Func<ScimUser, string>? incomingUserName = null)
    {
        var row = await db.Set<ScimUser>().AsNoTracking().FirstOrDefaultAsync(s => s.OrganizationId == orgId && s.Id == id, ct);
        if (row is null) return null;

        var accountId = row.AppUserId;
        var attached = false;
        for (var attempt = 0; attempt < 2 && accountId is null && row.Ownership == ScimOwnership.Pending; attempt++)
        {
            string[] names = incomingUserName is null ? [row.UserName] : [incomingUserName(row), row.UserName];
            foreach (var email in names.Select(n => n.Trim().ToLowerInvariant()).Distinct())
            {
                var account = await db.Set<AppUser>()
                    .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Email] = {0} AND [DeletedAtUtc] IS NULL", email)
                    .FirstOrDefaultAsync(ct);
                if (account is not null && await AttachRowAsync(db, orgId, account.Id, id, row.UserName, ct) > 0)
                {
                    accountId = account.Id;
                    attached = true;
                    break;
                }
            }

            if (attached) break;

            // Nothing attached. When a concurrent rename changed the userName, try once more with the stored one. No lock on this read:
            // D13 takes the AppUser row first, and the UPDATE above re-checks the userName atomically.
            var fresh = await db.Set<ScimUser>().AsNoTracking().FirstOrDefaultAsync(s => s.OrganizationId == orgId && s.Id == id, ct);
            if (fresh is null) return null;
            if (string.Equals(fresh.UserName, row.UserName, StringComparison.Ordinal)) break;
            row = fresh;
            accountId = row.AppUserId;
        }

        for (var pass = 0; ; pass++)
        {
            AppUser? user = null;
            if (accountId is { } userId)
            {
                user = await db.Set<AppUser>()
                    .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", userId)
                    .FirstOrDefaultAsync(ct);
            }

            var su = await db.Set<ScimUser>()
                .FromSqlRaw("SELECT * FROM [ScimUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [OrganizationId] = {1}", id, orgId)
                .FirstOrDefaultAsync(ct);
            if (su is null) return null;
            if (su.AppUserId == accountId) return (su, user, attached);
            if (pass >= 1) throw ScimRequestException.Conflict();

            db.ChangeTracker.Clear();
            accountId = su.AppUserId;
        }
    }

    private static Task<OrgMember?> LockMemberAsync(WaDbContext db, Guid orgId, Guid userId, CancellationToken ct) =>
        db.Set<OrgMember>()
            .FromSqlRaw("SELECT * FROM [OrgMember] WITH (UPDLOCK, ROWLOCK) WHERE [OrganizationId] = {0} AND [AppUserId] = {1}", orgId, userId)
            .FirstOrDefaultAsync(ct);

    // D-52 A: Created (deprovisioned) = full deprovision and session end; Linked/confirmed = only this organization's membership and SSO link end, sessions stay (owner decision). Idempotent.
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

        if (member is { LeftAtUtc: null }) member.LeftAtUtc = now;

        // Open invites for this address end in the same transaction (as OrgMemberStore.RemoveAsync does).
        var open = await db.Set<AuthToken>()
            .Where(t => t.Purpose == AuthToken.OrgInvitePurpose && t.OrganizationId == orgId && t.Email == user.Email && t.RedeemedAtUtc == null)
            .ToListAsync(ct);
        foreach (var token in open) token.RedeemedAtUtc = now;
        ClearExternalId(orgId, user);
    }

    // The SSO link of this organization ("{orgId:n}:{subject}") ends with the offboarding; another organization's link stays.
    private static void ClearExternalId(Guid orgId, AppUser user)
    {
        if (user.ExternalId?.StartsWith(orgId.ToString("n") + ":", StringComparison.Ordinal) == true) user.ExternalId = null;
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
