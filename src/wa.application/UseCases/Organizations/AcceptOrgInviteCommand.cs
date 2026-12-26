using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>The signed-in user accepts an organization invite (US-040-02).</summary>
/// <param name="UserId">The session user.</param>
/// <param name="Token">Raw token from the invite email.</param>
public sealed record AcceptOrgInviteCommand(Guid UserId, string? Token) : IRequest<AcceptOrgInviteResult>;

/// <summary>Result of accepting an invite.</summary>
/// <param name="OrgId">The organization the user joined.</param>
/// <param name="Role">Wire name of the new role.</param>
public sealed record AcceptOrgInviteResult(Guid OrgId, string Role);
