using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>Persistence port for organization membership and invites (US-040-02). Implemented in wa.infrastructure.Persistence.</summary>
public interface IOrgMemberStore
{
    /// <summary>Reads the caller's role in the organization.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="userId">The caller.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The <see cref="OrgMemberRole"/> byte; <see langword="null"/> when the caller is not an active member.</returns>
    Task<byte?> GetCallerRoleAsync(Guid orgId, Guid userId, CancellationToken ct);

    /// <summary>Lists every membership of the organization (active and left) and its open invites (not redeemed, not ended at <paramref name="nowUtc"/>), unordered (TA-4.2 #52).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="nowUtc">The current UTC time; invites ending at or before it are left out.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>One row per member and per open invite.</returns>
    Task<IReadOnlyList<OrgMemberListItem>> ListAsync(Guid orgId, DateTime nowUtc, CancellationToken ct);

    /// <summary>
    /// In one transaction: skips addresses that are already active members, closes any open invite for the same (organization, address),
    /// inserts the new invites and one audit row per invite.
    /// </summary>
    /// <param name="batch">What to write.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The invites that were written and the addresses that were skipped.</returns>
    Task<OrgInviteBatchResult> InviteAsync(OrgInviteBatch batch, CancellationToken ct);

    /// <summary>Redeems an invite for the signed-in user and adds the membership, in one transaction.</summary>
    /// <param name="userId">The signed-in user.</param>
    /// <param name="tokenHash">SHA-256 hex of the raw token.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome; the organization id is set when the outcome is not <see cref="OrgAcceptOutcome.NotFound"/>.</returns>
    Task<OrgAcceptResult> AcceptAsync(Guid userId, string tokenHash, DateTime nowUtc, CancellationToken ct);

    /// <summary>Changes a member's role; refuses a change that leaves no active OrgAdmin.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="actorId">The acting admin.</param>
    /// <param name="targetId">The member.</param>
    /// <param name="role">The new <see cref="OrgMemberRole"/> byte.</param>
    /// <param name="ipHash">HMAC of the client IP; null when unknown.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome.</returns>
    Task<OrgMemberOutcome> UpdateRoleAsync(Guid orgId, Guid actorId, Guid targetId, byte role, string? ipHash, CancellationToken ct);

    /// <summary>Removes a member, cancels their open invites and re-homes their organization transfers, in one transaction.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="actorId">The acting admin.</param>
    /// <param name="targetId">The member.</param>
    /// <param name="ipHash">HMAC of the client IP; null when unknown.</param>
    /// <param name="nowUtc">The current UTC time, stored as <see cref="OrgMember.LeftAtUtc"/>.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome with the counts.</returns>
    Task<OrgRemoveResult> RemoveAsync(Guid orgId, Guid actorId, Guid targetId, string? ipHash, DateTime nowUtc, CancellationToken ct);
}

/// <summary>One invite to write.</summary>
/// <param name="TokenId">Id of the token row; also the audit entity id.</param>
/// <param name="Email">Normalized invitee address; PII (TA-9.4).</param>
/// <param name="TokenHash">SHA-256 hex of the raw token.</param>
/// <param name="ExpiresAtUtc">UTC end of the invite.</param>
public sealed record OrgInviteDraft(Guid TokenId, string Email, string TokenHash, DateTime ExpiresAtUtc);

/// <summary>A batch of invites from one admin.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="ActorId">The inviting admin.</param>
/// <param name="IpHash">HMAC of the client IP; null when unknown.</param>
/// <param name="NowUtc">The current UTC time (stored as the token creation time).</param>
/// <param name="Invites">The invites to write.</param>
public sealed record OrgInviteBatch(Guid OrgId, Guid ActorId, string? IpHash, DateTime NowUtc, IReadOnlyList<OrgInviteDraft> Invites);

/// <summary>What <see cref="IOrgMemberStore.InviteAsync"/> did.</summary>
/// <param name="Created">The invites that were written.</param>
/// <param name="AlreadyMembers">Addresses skipped because they belong to an active member.</param>
public sealed record OrgInviteBatchResult(IReadOnlyList<OrgInviteDraft> Created, IReadOnlyList<string> AlreadyMembers);

/// <summary>Outcome of accepting an invite.</summary>
public enum OrgAcceptOutcome
{
    /// <summary>The user joined.</summary>
    Joined,
    /// <summary>The token is unknown, or is not an invite.</summary>
    NotFound,
    /// <summary>The invite ended, or was closed by a newer invite or a removal.</summary>
    Expired,
    /// <summary>The user already used this invite.</summary>
    AlreadyRedeemed,
    /// <summary>The signed-in address is not the invited one.</summary>
    EmailMismatch
}

/// <summary>Result of <see cref="IOrgMemberStore.AcceptAsync"/>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="OrgId">The organization of the invite; empty when <see cref="OrgAcceptOutcome.NotFound"/>.</param>
/// <param name="ScimDeactivatedId">The inactive SCIM resource that ended the membership in the same transaction; null when none did.</param>
public sealed record OrgAcceptResult(OrgAcceptOutcome Outcome, Guid OrgId, Guid? ScimDeactivatedId = null);

/// <summary>Outcome of a role change or removal.</summary>
public enum OrgMemberOutcome
{
    /// <summary>The member was changed.</summary>
    Done,
    /// <summary>The member already had that role; nothing was written.</summary>
    Unchanged,
    /// <summary>The target is not an active member.</summary>
    TargetNotFound,
    /// <summary>The change would leave no active OrgAdmin (EC-040-2).</summary>
    LastAdmin
}

/// <summary>Result of <see cref="IOrgMemberStore.RemoveAsync"/>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="ReHomed">Transfers made anonymous.</param>
/// <param name="CancelledInvites">Open invites of the member's address that were closed.</param>
public sealed record OrgRemoveResult(OrgMemberOutcome Outcome, int ReHomed, int CancelledInvites);
