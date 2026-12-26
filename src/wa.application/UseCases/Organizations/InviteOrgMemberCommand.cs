using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Invites people to an organization by email (US-040-02, endpoint 53).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
/// <param name="Emails">Raw address list from the request body.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record InviteOrgMemberCommand(Guid OrgId, Guid UserId, string? Emails, string? ClientIp) : IRequest<InviteOrgMemberResult>;

/// <summary>One invite that was issued.</summary>
/// <param name="InviteId">The invite token id.</param>
/// <param name="Email">The invitee's address; PII (TA-9.4).</param>
/// <param name="ExpiresAtUtc">UTC end of the invite.</param>
public sealed record OrgInviteCreated(Guid InviteId, string Email, DateTime ExpiresAtUtc);

/// <summary>Result of an invite request.</summary>
/// <param name="Invites">The invites that were issued.</param>
/// <param name="AlreadyMembers">Addresses skipped because they are active members.</param>
public sealed record InviteOrgMemberResult(IReadOnlyList<OrgInviteCreated> Invites, IReadOnlyList<string> AlreadyMembers);
