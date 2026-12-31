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
        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        if (request.RequiredGroup is not null)
        {
            // US-038-05 (FR-038-4): the required group is a partial update, never mixed with other fields.
            if (request.TenantId is not null || request.ClientId is not null || request.Enforced is not null) throw OrganizationValidationException.ForRequiredGroupAlone();
            var group = request.RequiredGroup.Trim();
            if (group.Length > IdpConfig.RequiredGroupMaxLength || group.Any(c => c < 0x20 || c > 0x7E)) throw OrganizationValidationException.ForRequiredGroupInvalid();
            return await _store.SetRequiredGroupAsync(request.OrgId, IdpProvider.EntraOidc, group.Length == 0 ? null : group, request.UserId, ipHash, cancellationToken)
                ?? throw new OrgNotFoundException();
        }

        if (request.Enforced is { } enforced)
        {
            // US-038-04 (FR-038-5): enforcement is a partial update, never mixed with the identifiers.
            if (request.TenantId is not null || request.ClientId is not null) throw OrganizationValidationException.ForEnforcedAlone();
            // D-4 B: proof the configuration works end to end — at least one member already signed in with it.
            if (enforced)
            {
                var rows = await _store.ListAsync(request.OrgId, cancellationToken);
                if (!rows.Any(r => r.Provider == IdpProvider.EntraOidc)) throw new OrgNotFoundException(); // no config → 404 before the member check
                if (await _store.CountLinkedMembersAsync(request.OrgId, cancellationToken) == 0)
                    throw OrganizationValidationException.ForEnforceNeedsLinkedMember();
            }
            return await _store.SetEnforcedAsync(request.OrgId, IdpProvider.EntraOidc, enforced, request.UserId, ipHash, cancellationToken)
                ?? throw new OrgNotFoundException();
        }

        if (!IdpIdentifiers.TryNormalizeTenantId(request.TenantId, out var tenantId)) throw OrganizationValidationException.ForTenantIdInvalid();
        if (!IdpIdentifiers.TryNormalizeClientId(request.ClientId, out var clientId)) throw OrganizationValidationException.ForClientIdInvalid();
        return await _store.SaveAsync(request.OrgId, IdpProvider.EntraOidc, tenantId, clientId, request.UserId, ipHash, cancellationToken);
    }
}
