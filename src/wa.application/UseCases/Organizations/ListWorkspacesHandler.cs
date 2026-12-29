using MediatR;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-01: lists the workspaces with member count and usage; OrgAdmin only, General first.</summary>
/// <param name="members">Membership port, for the admin check.</param>
/// <param name="workspaces">Workspace persistence port.</param>
/// <param name="transfers">Source of the usage meters the quota check reads.</param>
public sealed class ListWorkspacesHandler(IOrgMemberStore members, IWorkspaceStore workspaces, ITransferStore transfers)
    : IRequestHandler<ListWorkspacesQuery, IReadOnlyList<WorkspaceSummary>>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IWorkspaceStore _workspaces = workspaces;
    private readonly ITransferStore _transfers = transfers;

    /// <inheritdoc />
    public async Task<IReadOnlyList<WorkspaceSummary>> Handle(ListWorkspacesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);

        var rows = await _workspaces.ListAsync(request.OrgId, cancellationToken);
        var activeMembers = await _workspaces.CountActiveMembersAsync(request.OrgId, cancellationToken);
        var items = new List<WorkspaceSummary>(rows.Count);
        foreach (var row in rows.OrderByDescending(IsGeneral)) // stable sort: General first, the rest stay in name order
        {
            // OrgMember has no workspace column yet, so every active member is in General (FR-043-2).
            var memberCount = IsGeneral(row) ? activeMembers : 0;
            items.Add(new WorkspaceSummary(row.Id, row.Name, row.Description, row.PlanCode, row.Status, memberCount,
                await _transfers.GetWorkspaceActiveStorageBytesAsync(row.Id, cancellationToken),
                await _transfers.GetWorkspaceActiveTransferCountAsync(row.Id, cancellationToken), row.CreatedAtUtc));
        }

        return items;
    }

    private static bool IsGeneral(WorkspaceRow row) => string.Equals(row.Name, Workspace.GeneralName, StringComparison.Ordinal);
}
