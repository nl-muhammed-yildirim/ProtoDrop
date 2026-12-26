using MediatR;
using wa.application.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-02 (FR-040-3, EC-040-2): removes a member, cancels their open invites and re-homes their organization transfers in one transaction.</summary>
/// <param name="store">Persistence port for membership and invites.</param>
/// <param name="telemetry">Hashes the client IP for the audit row.</param>
/// <param name="time">Clock source.</param>
public sealed class RemoveOrgMemberHandler(IOrgMemberStore store, WaTelemetryReporter telemetry, TimeProvider time) : IRequestHandler<RemoveOrgMemberCommand, RemoveOrgMemberResult>
{
    private readonly IOrgMemberStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not a member, or the target is not active.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrgLastAdminException">The removal would leave no active OrgAdmin.</exception>
    public async Task<RemoveOrgMemberResult> Handle(RemoveOrgMemberCommand request, CancellationToken cancellationToken)
    {
        await OrgAdminAccess.RequireAdminAsync(_store, request.OrgId, request.ActorId, cancellationToken);

        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        var result = await _store.RemoveAsync(request.OrgId, request.ActorId, request.TargetId, ipHash, _time.GetUtcNow().UtcDateTime, cancellationToken);
        return result.Outcome switch
        {
            OrgMemberOutcome.TargetNotFound => throw new OrgNotFoundException(),
            OrgMemberOutcome.LastAdmin => throw new OrgLastAdminException(),
            _ => new RemoveOrgMemberResult(request.TargetId, result.ReHomed)
        };
    }
}
