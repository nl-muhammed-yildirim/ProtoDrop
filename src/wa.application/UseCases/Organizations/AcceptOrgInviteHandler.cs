using System.Security.Cryptography;
using System.Text;
using MediatR;
using wa.application.Ports;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Scim;
using wa.domain;
using wa.domain.Scim;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-02 (FR-040-3, AC-040-2): turns an invite into a Member row. Unknown, ended and replaced tokens all answer LINK_EXPIRED (no leak).</summary>
/// <param name="store">Persistence port for membership and invites.</param>
/// <param name="events">Publishes <c>scim.user_synced</c> when an inactive SCIM resource ended the new membership.</param>
/// <param name="time">Clock source.</param>
public sealed class AcceptOrgInviteHandler(IOrgMemberStore store, IEventPublisher events, TimeProvider time) : IRequestHandler<AcceptOrgInviteCommand, AcceptOrgInviteResult>
{
    private readonly IOrgMemberStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="OrganizationValidationException">The token is missing or not base64.</exception>
    /// <exception cref="LinkExpiredException">The token is unknown, ended or replaced.</exception>
    /// <exception cref="OrgInviteRedeemedException">The user already used this invite.</exception>
    /// <exception cref="OrganizationForbiddenException">The signed-in address is not the invited one.</exception>
    public async Task<AcceptOrgInviteResult> Handle(AcceptOrgInviteCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Token)) throw OrganizationValidationException.ForTokenInvalid();
        try { _ = Convert.FromBase64String(request.Token); }
        catch (FormatException) { throw OrganizationValidationException.ForTokenInvalid(); }

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(request.Token)));
        var now = _time.GetUtcNow().UtcDateTime;
        var result = await _store.AcceptAsync(request.UserId, hash, now, cancellationToken);
        if (result.ScimDeactivatedId is { } scimId)
            await ScimUserSyncedEmitter.EmitAsync(_events, now, result.OrgId, scimId, ScimProtocol.ActionDeactivated, cancellationToken);
        return result.Outcome switch
        {
            OrgAcceptOutcome.Joined => new AcceptOrgInviteResult(result.OrgId, OrgMemberRole.WireName(OrgMemberRole.Member)),
            OrgAcceptOutcome.AlreadyRedeemed => throw new OrgInviteRedeemedException(),
            OrgAcceptOutcome.EmailMismatch => throw OrganizationForbiddenException.ForEmailMismatch(),
            _ => throw LinkExpiredException.ForLinkExpired()
        };
    }
}
