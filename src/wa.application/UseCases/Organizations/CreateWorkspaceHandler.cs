using MediatR;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Collections;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-01: creates a workspace; OrgAdmin only, name unique per organization.</summary>
/// <param name="members">Membership port, for the admin check.</param>
/// <param name="workspaces">Workspace persistence port.</param>
/// <param name="telemetry">Hashes the caller address for the audit row.</param>
/// <param name="time">Clock.</param>
public sealed class CreateWorkspaceHandler(IOrgMemberStore members, IWorkspaceStore workspaces, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<CreateWorkspaceCommand, WorkspaceSummary>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IWorkspaceStore _workspaces = workspaces;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    public async Task<WorkspaceSummary> Handle(CreateWorkspaceCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);

        var name = CollectionText.NormalizeTitle(request.Name);
        if (name.Length == 0) throw OrganizationValidationException.ForNameRequired();
        if (name.Length > Workspace.NameMaxLength) throw OrganizationValidationException.ForWorkspaceNameTooLong();
        var description = CollectionText.NormalizeDescription(request.Description);
        if (description?.Length > Workspace.DescriptionMaxLength) throw OrganizationValidationException.ForWorkspaceDescriptionTooLong();
        if (string.Equals(name, Workspace.GeneralName, StringComparison.OrdinalIgnoreCase))
            throw new WorkspaceNameTakenException(Workspace.GeneralName); // EC-043-6

        var now = _time.GetUtcNow().UtcDateTime;
        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        var draft = new WorkspaceDraft(Guid.NewGuid(), request.OrgId, request.UserId, name, description, ipHash, now);
        var created = await _workspaces.CreateAsync(draft, cancellationToken);
        if (created.ExistingName is { } existing) throw new WorkspaceNameTakenException(existing);
        return new WorkspaceSummary(draft.Id, name, description, created.PlanCode!, Workspace.ActiveStatus, 0, 0, 0, now);
    }
}
