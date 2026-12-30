using MediatR;
using wa.application.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>
/// US-040-01 (FR-040-1, FR-040-5, FR-041-3): renames the organization. Order: OrgAdmin check, region refusal, name rule (shared with create), one store transaction
/// that writes the name and the <c>org.updated</c> audit row.
/// </summary>
/// <param name="members">Reads the caller's role.</param>
/// <param name="store">Persistence port for organizations.</param>
/// <param name="telemetry">Hashes the client IP for the audit row.</param>
public sealed class UpdateOrganizationHandler(IOrgMemberStore members, IOrganizationStore store, WaTelemetryReporter telemetry)
    : IRequestHandler<UpdateOrganizationCommand, MyOrgSummary>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IOrganizationStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member, or the organization vanished.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrgResidencyImmutableException">The body carried a region.</exception>
    /// <exception cref="OrganizationValidationException">The name is empty or too long.</exception>
    public async Task<MyOrgSummary> Handle(UpdateOrganizationCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        if (request.HasRegion) throw new OrgResidencyImmutableException();
        var name = OrganizationName.Validate(request.Name);
        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        return await _store.RenameAsync(new OrganizationRename(request.OrgId, request.UserId, name, ipHash), cancellationToken)
            ?? throw new OrgNotFoundException();
    }
}
