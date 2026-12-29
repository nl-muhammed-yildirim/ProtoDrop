using MediatR;
using wa.application.Limits;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// US-043-04 (FR-043-6, AC-043-3): personal users keep the plain list; an org member is forced to the session workspace (the parameter is ignored);
/// an org admin defaults to every workspace and may pick one of the organization's workspaces. My Files stays owner-scoped (FR-045-7).
/// </summary>
/// <param name="planContext">Resolves the session's sending workspace and its organization.</param>
/// <param name="members">Membership port, for the caller's role.</param>
/// <param name="workspaces">Workspace persistence port, for the admin's choices.</param>
public sealed class GetMyFilesScopeHandler(IPlanContextAccessor planContext, IOrgMemberStore members, IWorkspaceStore workspaces)
    : IRequestHandler<GetMyFilesScopeQuery, MyFilesScope>
{
    private readonly IPlanContextAccessor _planContext = planContext;
    private readonly IOrgMemberStore _members = members;
    private readonly IWorkspaceStore _workspaces = workspaces;

    /// <inheritdoc />
    /// <exception cref="MyFilesWorkspaceInvalidException">An org admin asked for a workspace that is not one of the organization's.</exception>
    public async Task<MyFilesScope> Handle(GetMyFilesScopeQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var session = await _planContext.GetSendingWorkspaceAsync(cancellationToken);
        if (session?.OrganizationId is not { } orgId) return new MyFilesScope(null, null);

        var role = await _members.GetCallerRoleAsync(orgId, request.UserId, cancellationToken);
        if (role != OrgMemberRole.OrgAdmin) return new MyFilesScope(session.WorkspaceId, null);

        var rows = await _workspaces.ListAsync(orgId, cancellationToken);
        var options = rows
            .OrderByDescending(r => string.Equals(r.Name, Workspace.GeneralName, StringComparison.Ordinal)) // stable: General first, the rest by name
            .Select(r => new MyFilesWorkspaceOption(r.Id, r.Name, r.Status != Workspace.ActiveStatus))
            .ToList();
        if (request.WorkspaceId is not { } picked) return new MyFilesScope(null, options);
        if (options.All(o => o.Id != picked)) throw new MyFilesWorkspaceInvalidException();
        return new MyFilesScope(picked, options);
    }
}
