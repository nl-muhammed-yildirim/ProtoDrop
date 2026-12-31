using MediatR;
using wa.application.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>US-039-03 (FR-039-2, EC-039-3): revokes the SCIM secret at once. Nothing to revoke is 404.</summary>
/// <param name="members">Reads the caller's role.</param>
/// <param name="store">Persistence port for the secret hashes.</param>
/// <param name="telemetry">Hashes the client IP for the audit row.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class RevokeScimSecretHandler(IOrgMemberStore members, IScimSecretStore store, WaTelemetryReporter telemetry, TimeProvider timeProvider)
    : IRequestHandler<RevokeScimSecretCommand, Unit>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IScimSecretStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member, or there is nothing to revoke.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    public async Task<Unit> Handle(RevokeScimSecretCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        if (!await _store.RevokeAsync(request.OrgId, request.PreviousOnly, _timeProvider.GetUtcNow().UtcDateTime, request.UserId, ipHash, cancellationToken)) throw new OrgNotFoundException();
        return Unit.Value;
    }
}
