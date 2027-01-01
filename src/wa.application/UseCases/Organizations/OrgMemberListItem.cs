namespace wa.application.UseCases.Organizations;

/// <summary>One row of the member list (TA-4.2 #52): a membership or an open invite.</summary>
/// <param name="UserId">The member's account; <see langword="null"/> on an invite.</param>
/// <param name="InviteId">The invite's token row id; <see langword="null"/> on a member.</param>
/// <param name="Name">The member's display name (PII, TA-9.4); <see langword="null"/> on an invite.</param>
/// <param name="Email">The member's or invitee's email address (PII, TA-9.4).</param>
/// <param name="Role">The <c>OrgMemberRole</c> byte; <see langword="null"/> on an invite.</param>
/// <param name="Status">One of the <see cref="OrgMemberListStatus"/> values.</param>
/// <param name="JoinedAtUtc">When the member joined; <see langword="null"/> on an invite.</param>
/// <param name="LeftAtUtc">When the member left; <see langword="null"/> unless the status is left.</param>
/// <param name="ExpiresAtUtc">When the invite ends; <see langword="null"/> on a member.</param>
/// <param name="WorkspaceId">The member's workspace; <see langword="null"/> means General or an invite.</param>
/// <param name="Provisioned">True when an identity provider's SCIM resource of this organization points at the member (US-039-01).</param>
public sealed record OrgMemberListItem(
    Guid? UserId,
    Guid? InviteId,
    string? Name,
    string Email,
    byte? Role,
    string Status,
    DateTime? JoinedAtUtc,
    DateTime? LeftAtUtc,
    DateTime? ExpiresAtUtc,
    Guid? WorkspaceId,
    bool Provisioned = false);
