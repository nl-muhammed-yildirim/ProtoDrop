using System.Security.Cryptography;
using System.Text;
using MediatR;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Auth;
using wa.domain;
using wa.domain.Correlation;

namespace wa.application.UseCases.Organizations;

/// <summary>
/// US-040-02 (FR-040-2): issues one single-use invite per address. Order: role check, parse, plan cap, self check, one store transaction,
/// then one <c>org.member.invited</c> event per invite. Only the SHA-256 of the token is stored; the raw token travels in the event (TA-9.1).
/// </summary>
/// <param name="store">Persistence port for membership and invites.</param>
/// <param name="users">Reads the caller's own address.</param>
/// <param name="plan">Plan context of the current request (MAX_EMAILS).</param>
/// <param name="events">Publishes the invite events.</param>
/// <param name="telemetry">Hashes the client IP for the audit row.</param>
/// <param name="time">Clock source.</param>
public sealed class InviteOrgMemberHandler(IOrgMemberStore store, IAppUserStore users, IPlanContextAccessor plan, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<InviteOrgMemberCommand, InviteOrgMemberResult>
{
    private readonly IOrgMemberStore _store = store;
    private readonly IAppUserStore _users = users;
    private readonly IPlanContextAccessor _plan = plan;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">The list is empty, has an invalid address, or is longer than MAX_EMAILS.</exception>
    /// <exception cref="OrgSelfInviteException">The list holds the caller's own address.</exception>
    /// <exception cref="OrganizationUserMissingException">The caller no longer exists.</exception>
    public async Task<InviteOrgMemberResult> Handle(InviteOrgMemberCommand request, CancellationToken cancellationToken)
    {
        await OrgAdminAccess.RequireAdminAsync(_store, request.OrgId, request.UserId, cancellationToken);

        var emails = OrgInviteAddresses.Parse(request.Emails);
        var limits = (await _plan.GetAsync(cancellationToken)).Limits;
        if (emails.Count > limits.MaxEmails) throw OrganizationValidationException.ForTooManyEmails(limits.MaxEmails); // inclusive cap (TA-3.4)

        var caller = await _users.GetByIdAsync(request.UserId, cancellationToken) ?? throw new OrganizationUserMissingException();
        if (emails.Contains(caller.Email.Trim().ToLowerInvariant(), StringComparer.Ordinal)) throw new OrgSelfInviteException();

        var now = _time.GetUtcNow().UtcDateTime;
        var expires = OrgInvite.ExpiresAtUtc(now);
        var raw = new Dictionary<Guid, string>();
        var drafts = new List<OrgInviteDraft>();
        foreach (var email in emails)
        {
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var id = Guid.NewGuid();
            raw[id] = token;
            drafts.Add(new OrgInviteDraft(id, email, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))), expires));
        }

        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        var written = await _store.InviteAsync(new OrgInviteBatch(request.OrgId, request.UserId, ipHash, now, drafts), cancellationToken);

        foreach (var invite in written.Created)
        {
            await _events.PublishAsync(new EventEnvelope
            {
                EventId = Guid.NewGuid(),
                Type = EventType.OrgMemberInvited,
                Version = 1,
                OccurredAtUtc = now,
                CorrelationId = GetCorrelationGuid(),
                PartitionKey = request.OrgId.ToString("n"),
                Payload = new { orgId = request.OrgId, inviteId = invite.TokenId, token = raw[invite.TokenId] }
            }, cancellationToken);
        }

        return new InviteOrgMemberResult(written.Created.Select(i => new OrgInviteCreated(i.TokenId, i.Email, i.ExpiresAtUtc)).ToList(), written.AlreadyMembers);
    }

    private static Guid GetCorrelationGuid()
    {
        var traceId = CorrelationContext.CurrentRequest?.TraceId;
        if (traceId is not null && traceId.Length == 32)
        {
            var hex = traceId.Replace("-", "");
            if (hex.Length == 32 && hex.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return new Guid(hex);
        }
        return Guid.NewGuid();
    }
}

/// <summary>Shared caller check of the member endpoints (D4): not a member is 404, a member without the admin role is 403.</summary>
internal static class OrgAdminAccess
{
    /// <summary>Throws unless the user is an active OrgAdmin of the organization.</summary>
    /// <param name="store">Persistence port.</param>
    /// <param name="orgId">The organization.</param>
    /// <param name="userId">The caller.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <exception cref="OrgNotFoundException">The caller is not an active member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is a member without the OrgAdmin role.</exception>
    internal static async Task RequireAdminAsync(IOrgMemberStore store, Guid orgId, Guid userId, CancellationToken ct)
    {
        var role = await store.GetCallerRoleAsync(orgId, userId, ct) ?? throw new OrgNotFoundException();
        if (role != OrgMemberRole.OrgAdmin) throw OrganizationForbiddenException.ForNotAdmin();
    }
}
