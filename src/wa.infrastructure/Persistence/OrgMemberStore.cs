using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-040-02: <see cref="IOrgMemberStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// Every mutation is one transaction that also writes its org audit rows (insert-only, database clock - EC-040-6).
/// Updates go through tracked entities, never bulk statements, so the append-only guard on the audit table stays green.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class OrgMemberStore(IDbContextFactory<WaDbContext> factory) : IOrgMemberStore
{
    private const string InsertAudit =
        "INSERT INTO dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, ActorEmail, Action, EntityType, EntityId, IpHash, AtUtc, DetailsJson) " +
        "VALUES (@org, @actor, NULL, @action, @etype, @eid, @ip, SYSUTCDATETIME(), @details)";

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<byte?> GetCallerRoleAsync(Guid orgId, Guid userId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<OrgMember>().AsNoTracking()
            .Where(m => m.OrganizationId == orgId && m.AppUserId == userId && m.LeftAtUtc == null)
            .Select(m => (byte?)m.Role)
            .FirstOrDefaultAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrgMemberListItem>> ListAsync(Guid orgId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var members = await (from m in db.Set<OrgMember>().AsNoTracking()
                             where m.OrganizationId == orgId
                             join u in db.Set<AppUser>().AsNoTracking() on m.AppUserId equals u.Id
                             select new
                             {
                                 m.AppUserId,
                                 u.DisplayName,
                                 u.Email,
                                 m.Role,
                                 m.JoinedAtUtc,
                                 m.LeftAtUtc,
                                 m.WorkspaceId,
                                 Provisioned = db.Set<wa.domain.Scim.ScimUser>().Any(s => s.OrganizationId == orgId && s.AppUserId == m.AppUserId)
                             }).ToListAsync(ct);
        var invites = await db.Set<AuthToken>().AsNoTracking()
            .Where(t => t.Purpose == AuthToken.OrgInvitePurpose && t.OrganizationId == orgId && t.RedeemedAtUtc == null && t.ExpiresAtUtc > nowUtc)
            .Select(t => new { t.Id, t.Email, t.ExpiresAtUtc }).ToListAsync(ct);

        var rows = members.Select(m => new OrgMemberListItem(m.AppUserId, null, m.DisplayName, m.Email, m.Role,
            m.LeftAtUtc == null ? OrgMemberListStatus.Active : OrgMemberListStatus.Left, m.JoinedAtUtc, m.LeftAtUtc, null, m.WorkspaceId, m.Provisioned)).ToList();
        rows.AddRange(invites.Select(i => new OrgMemberListItem(null, i.Id, null, i.Email, null, OrgMemberListStatus.Invited, null, null, i.ExpiresAtUtc, null)));
        return rows;
    }

    /// <inheritdoc />
    public async Task<OrgInviteBatchResult> InviteAsync(OrgInviteBatch batch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(batch);
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var emails = batch.Invites.Select(i => i.Email).ToList();
        var memberEmails = (await (
            from m in db.Set<OrgMember>().AsNoTracking()
            join u in db.Set<AppUser>().AsNoTracking() on m.AppUserId equals u.Id
            where m.OrganizationId == batch.OrgId && m.LeftAtUtc == null && emails.Contains(u.Email)
            select u.Email).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var created = new List<OrgInviteDraft>();
        var skipped = new List<string>();
        foreach (var invite in batch.Invites)
        {
            if (memberEmails.Contains(invite.Email))
            {
                skipped.Add(invite.Email);
                continue;
            }

            // Re-invite is one click: the older open invite for the same address is closed.
            var open = await db.Set<AuthToken>()
                .Where(t => t.Purpose == AuthToken.OrgInvitePurpose && t.OrganizationId == batch.OrgId && t.Email == invite.Email && t.RedeemedAtUtc == null)
                .ToListAsync(ct);
            foreach (var old in open) old.RedeemedAtUtc = batch.NowUtc;

            db.Set<AuthToken>().Add(new AuthToken
            {
                Id = invite.TokenId,
                Email = invite.Email,
                TokenHash = invite.TokenHash,
                Purpose = AuthToken.OrgInvitePurpose,
                OrganizationId = batch.OrgId,
                ExpiresAtUtc = invite.ExpiresAtUtc,
                CreatedAtUtc = batch.NowUtc
            });
            created.Add(invite);
        }

        await db.SaveChangesAsync(ct);
        foreach (var invite in created)
            await WriteAuditAsync(db, batch.OrgId, batch.ActorId, OrgAuditEntry.MemberInvitedAction, OrgAuditEntry.InviteEntityType, invite.TokenId, batch.IpHash, null, ct);

        await tx.CommitAsync(ct);
        return new OrgInviteBatchResult(created, skipped);
    }

    /// <inheritdoc />
    public async Task<OrgAcceptResult> AcceptAsync(Guid userId, string tokenHash, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var token = await db.Set<AuthToken>()
            .FromSqlRaw("SELECT * FROM [AuthToken] WITH (UPDLOCK, ROWLOCK) WHERE [TokenHash] = {0}", tokenHash)
            .FirstOrDefaultAsync(ct);
        if (token is null || token.Purpose != AuthToken.OrgInvitePurpose || token.OrganizationId is not { } orgId)
            return new OrgAcceptResult(OrgAcceptOutcome.NotFound, Guid.Empty);

        var user = await db.Set<AppUser>()
            .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [DeletedAtUtc] IS NULL", userId)
            .FirstOrDefaultAsync(ct);
        if (user is null) return new OrgAcceptResult(OrgAcceptOutcome.NotFound, Guid.Empty);

        if (nowUtc > token.ExpiresAtUtc) return new OrgAcceptResult(OrgAcceptOutcome.Expired, orgId);

        var member = await db.Set<OrgMember>().FirstOrDefaultAsync(m => m.OrganizationId == orgId && m.AppUserId == userId, ct);
        if (token.RedeemedAtUtc is not null)
        {
            var outcome = member is { LeftAtUtc: null } ? OrgAcceptOutcome.AlreadyRedeemed : OrgAcceptOutcome.Expired; // revoked or replaced looks like an ended link
            return new OrgAcceptResult(outcome, orgId);
        }

        if (!string.Equals(user.Email, token.Email, StringComparison.OrdinalIgnoreCase))
            return new OrgAcceptResult(OrgAcceptOutcome.EmailMismatch, orgId); // the token stays open

        token.RedeemedAtUtc = nowUtc;
        if (member is { LeftAtUtc: null })
        {
            // Already an active member (an admin invited by mistake): close the invite, change nothing else.
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new OrgAcceptResult(OrgAcceptOutcome.AlreadyRedeemed, orgId);
        }

        var inviterEmail = await (
            from a in db.Set<OrgAuditEntry>().AsNoTracking()
            join u in db.Set<AppUser>().AsNoTracking() on a.ActorAppUserId equals u.Id
            where a.OrganizationId == orgId && a.Action == OrgAuditEntry.MemberInvitedAction && a.EntityId == token.Id
            select u.Email).FirstOrDefaultAsync(ct);

        if (member is null)
        {
            db.Set<OrgMember>().Add(new OrgMember
            {
                OrganizationId = orgId,
                AppUserId = userId,
                Role = OrgMemberRole.Member,
                InvitedByEmail = inviterEmail,
                JoinedAtUtc = nowUtc
            });
        }
        else
        {
            member.LeftAtUtc = null; // a returning member
            member.WorkspaceId = null; // US-043-03 (D9): a returning member starts in General
            member.Role = OrgMemberRole.Member;
            member.InvitedByEmail = inviterEmail;
            member.JoinedAtUtc = nowUtc;
        }

        user.PrimaryOrgId ??= orgId; // first-org-wins (EC-040-1)
        await db.SaveChangesAsync(ct);
        await WriteAuditAsync(db, orgId, userId, OrgAuditEntry.MemberJoinedAction, OrgAuditEntry.MemberEntityType, userId, null, null, ct);
        // US-039-01: a pending SCIM resource for this address now has its member, so later offboarding reaches it. An inactive one ends the membership now.
        var scimDeactivated = await ScimUserStore.ApplyToJoinedMemberAsync(db, orgId, user, nowUtc, ct);
        await tx.CommitAsync(ct);
        return new OrgAcceptResult(OrgAcceptOutcome.Joined, orgId, scimDeactivated);
    }

    /// <inheritdoc />
    public async Task<OrgMemberOutcome> UpdateRoleAsync(Guid orgId, Guid actorId, Guid targetId, byte role, string? ipHash, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var members = await LockActiveMembersAsync(db, orgId, ct);
        var target = members.FirstOrDefault(m => m.AppUserId == targetId);
        if (target is null) return OrgMemberOutcome.TargetNotFound;
        if (target.Role == role) return OrgMemberOutcome.Unchanged;
        if (OrgMemberRules.WouldLeaveNoAdmin(members.Count(m => m.Role == OrgMemberRole.OrgAdmin), target.Role, role)) return OrgMemberOutcome.LastAdmin;

        var from = target.Role;
        target.Role = role;
        await db.SaveChangesAsync(ct);
        var details = JsonSerializer.Serialize(new { from = OrgMemberRole.WireName(from), to = OrgMemberRole.WireName(role) });
        await WriteAuditAsync(db, orgId, actorId, OrgAuditEntry.MemberRoleChangedAction, OrgAuditEntry.MemberEntityType, targetId, ipHash, details, ct);
        await tx.CommitAsync(ct);
        return OrgMemberOutcome.Done;
    }

    /// <inheritdoc />
    public async Task<OrgRemoveResult> RemoveAsync(Guid orgId, Guid actorId, Guid targetId, string? ipHash, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var members = await LockActiveMembersAsync(db, orgId, ct);
        var target = members.FirstOrDefault(m => m.AppUserId == targetId);
        if (target is null) return new OrgRemoveResult(OrgMemberOutcome.TargetNotFound, 0, 0);
        if (OrgMemberRules.WouldLeaveNoAdmin(members.Count(m => m.Role == OrgMemberRole.OrgAdmin), target.Role, null))
            return new OrgRemoveResult(OrgMemberOutcome.LastAdmin, 0, 0);

        target.LeftAtUtc = nowUtc;

        // Open invites for the removed member's address end in the same transaction.
        var email = await db.Set<AppUser>().AsNoTracking().Where(u => u.Id == targetId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        var cancelled = 0;
        if (email is not null)
        {
            var open = await db.Set<AuthToken>()
                .Where(t => t.Purpose == AuthToken.OrgInvitePurpose && t.OrganizationId == orgId && t.Email == email && t.RedeemedAtUtc == null)
                .ToListAsync(ct);
            foreach (var token in open) token.RedeemedAtUtc = nowUtc;
            cancelled = open.Count;
        }

        var reHomed = await TransferReHome.AnonymizeOwnedTransfersAsync(db, targetId, orgId, ct);
        await db.SaveChangesAsync(ct);
        var details = JsonSerializer.Serialize(new { reHomedTransfers = reHomed, cancelledInvites = cancelled });
        await WriteAuditAsync(db, orgId, actorId, OrgAuditEntry.MemberRemovedAction, OrgAuditEntry.MemberEntityType, targetId, ipHash, details, ct);
        await tx.CommitAsync(ct);
        return new OrgRemoveResult(OrgMemberOutcome.Done, reHomed, cancelled);
    }

    // Locks the organization's active member rows so two admin changes serialise and the last-admin check sees the committed state.
    private static Task<List<OrgMember>> LockActiveMembersAsync(WaDbContext db, Guid orgId, CancellationToken ct) =>
        db.Set<OrgMember>()
            .FromSqlRaw("SELECT * FROM [OrgMember] WITH (UPDLOCK, ROWLOCK) WHERE [OrganizationId] = {0} AND [LeftAtUtc] IS NULL", orgId)
            .ToListAsync(ct);

    private static Task<int> WriteAuditAsync(WaDbContext db, Guid orgId, Guid actorId, string action, string entityType, Guid entityId, string? ipHash, string? details, CancellationToken ct)
    {
        object[] parameters =
        [
            new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = orgId },
            new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = actorId },
            new SqlParameter("@action", SqlDbType.VarChar, OrgAuditEntry.ActionMaxLength) { Value = action },
            new SqlParameter("@etype", SqlDbType.VarChar, OrgAuditEntry.EntityTypeMaxLength) { Value = entityType },
            new SqlParameter("@eid", SqlDbType.UniqueIdentifier) { Value = entityId },
            new SqlParameter("@ip", SqlDbType.VarChar, OrgAuditEntry.HashMaxLength) { Value = (object?)ipHash ?? DBNull.Value },
            new SqlParameter("@details", SqlDbType.NVarChar, -1) { Value = (object?)details ?? DBNull.Value },
        ];
        return db.Database.ExecuteSqlRawAsync(InsertAudit, parameters, ct);
    }
}
