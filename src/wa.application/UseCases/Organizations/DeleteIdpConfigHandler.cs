using MediatR;
using wa.application.Telemetry;
using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>US-038-01 (FR-038-5): removes the Entra configuration; <c>Enforced</c> goes with the row. A missing row is 404.</summary>
/// <param name="members">Reads the caller's role.</param>
/// <param name="store">Persistence port for the configuration.</param>
/// <param name="telemetry">Hashes the client IP for the audit row.</param>
public sealed class DeleteIdpConfigHandler(IOrgMemberStore members, IIdpConfigStore store, WaTelemetryReporter telemetry)
    : IRequestHandler<DeleteIdpConfigCommand, Unit>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IIdpConfigStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member, or there is no configuration to remove.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">The provider is not Entra.</exception>
    public async Task<Unit> Handle(DeleteIdpConfigCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        if (request.Provider != IdpProvider.EntraOidc) throw OrganizationValidationException.ForIdpProviderUnsupported();
        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        if (!await _store.DeleteAsync(request.OrgId, IdpProvider.EntraOidc, request.UserId, ipHash, cancellationToken)) throw new OrgNotFoundException();
        return Unit.Value;
    }
}
