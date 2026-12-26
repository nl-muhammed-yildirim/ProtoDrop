using MediatR;
using wa.application.Telemetry;
using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-02 (FR-040-3, EC-040-2): changes a member's role. The role is read from the database per request, so a change is effective at once.</summary>
/// <param name="store">Persistence port for membership and invites.</param>
/// <param name="telemetry">Hashes the client IP for the audit row.</param>
public sealed class UpdateOrgMemberHandler(IOrgMemberStore store, WaTelemetryReporter telemetry) : IRequestHandler<UpdateOrgMemberCommand, UpdateOrgMemberResult>
{
    private readonly IOrgMemberStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not a member, or the target is not active.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">The role is not <c>member</c> or <c>orgAdmin</c>.</exception>
    /// <exception cref="OrgLastAdminException">The change would leave no active OrgAdmin.</exception>
    public async Task<UpdateOrgMemberResult> Handle(UpdateOrgMemberCommand request, CancellationToken cancellationToken)
    {
        await OrgAdminAccess.RequireAdminAsync(_store, request.OrgId, request.ActorId, cancellationToken);
        if (!OrgMemberRole.TryParse(request.Role, out var role)) throw OrganizationValidationException.ForRoleInvalid();

        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        return await _store.UpdateRoleAsync(request.OrgId, request.ActorId, request.TargetId, role, ipHash, cancellationToken) switch
        {
            OrgMemberOutcome.TargetNotFound => throw new OrgNotFoundException(),
            OrgMemberOutcome.LastAdmin => throw new OrgLastAdminException(),
            _ => new UpdateOrgMemberResult(request.TargetId, OrgMemberRole.WireName(role))
        };
    }
}
