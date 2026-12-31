using MediatR;
using wa.application.Telemetry;
using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>US-038-01 (FR-038-1): saves the Entra configuration. Order: OrgAdmin check, provider check, identifier normalization, one store transaction (row plus audit row).</summary>
/// <param name="members">Reads the caller's role.</param>
/// <param name="store">Persistence port for the configuration.</param>
/// <param name="telemetry">Hashes the client IP for the audit row.</param>
public sealed class SaveIdpConfigHandler(IOrgMemberStore members, IIdpConfigStore store, WaTelemetryReporter telemetry)
    : IRequestHandler<SaveIdpConfigCommand, IdpConfigSummary>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IIdpConfigStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">The provider is not Entra, or an identifier is invalid.</exception>
    public async Task<IdpConfigSummary> Handle(SaveIdpConfigCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        if (request.Provider != IdpProvider.EntraOidc) throw OrganizationValidationException.ForIdpProviderUnsupported();
        if (!IdpIdentifiers.TryNormalizeTenantId(request.TenantId, out var tenantId)) throw OrganizationValidationException.ForTenantIdInvalid();
        if (!IdpIdentifiers.TryNormalizeClientId(request.ClientId, out var clientId)) throw OrganizationValidationException.ForClientIdInvalid();
        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        return await _store.SaveAsync(request.OrgId, IdpProvider.EntraOidc, tenantId, clientId, request.UserId, ipHash, cancellationToken);
    }
}
