using MediatR;
using wa.application.Limits;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>
/// US-043-01: lists the workspaces with member count and usage; OrgAdmin only, General first.
/// Throws <see cref="InvalidOperationException"/> when a stored override value is invalid (fail closed).
/// </summary>
/// <param name="members">Membership port, for the admin check.</param>
/// <param name="workspaces">Workspace persistence port.</param>
/// <param name="transfers">Source of the usage meters the quota check reads.</param>
/// <param name="planContext">Resolves the limits that apply to each workspace (override, workspace plan, org plan).</param>
/// <param name="time">Clock for the 30-day sent window.</param>
public sealed class ListWorkspacesHandler(IOrgMemberStore members, IWorkspaceStore workspaces, ITransferStore transfers, IPlanContextAccessor planContext, TimeProvider time)
    : IRequestHandler<ListWorkspacesQuery, IReadOnlyList<WorkspaceSummary>>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IWorkspaceStore _workspaces = workspaces;
    private readonly ITransferStore _transfers = transfers;
    private readonly IPlanContextAccessor _planContext = planContext;
    private readonly TimeProvider _time = time;

    /// <summary>FR-043-5: the reporting window of the "sent" meter. A window fixed by the spec, not a limit.</summary>
    internal static readonly TimeSpan SentWindow = TimeSpan.FromDays(30);

    /// <inheritdoc />
    public async Task<IReadOnlyList<WorkspaceSummary>> Handle(ListWorkspacesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);

        var rows = await _workspaces.ListAsync(request.OrgId, cancellationToken);
        var memberCounts = await _workspaces.CountActiveMembersByWorkspaceAsync(request.OrgId, cancellationToken);
        var sent = await _workspaces.SumSentByWorkspaceAsync(request.OrgId, _time.GetUtcNow().UtcDateTime - SentWindow, cancellationToken);
        var items = new List<WorkspaceSummary>(rows.Count);
        foreach (var row in rows.OrderByDescending(IsGeneral)) // stable sort: General first, the rest stay in name order
        {
            // Fail closed, same rule as PlanContextAccessor: an unreadable stored value must not show as "inherited".
            if (!WorkspaceLimitsOverrides.TryParse(row.LimitsOverrides, out var overrides, out var error))
                throw new InvalidOperationException($"Workspace {row.Id:N} has invalid LimitsOverrides: {error}");
            var memberCount = memberCounts.GetValueOrDefault(row.Id);
            var plan = await _planContext.GetForWorkspaceAsync(row.Id, cancellationToken);
            var totals = sent.GetValueOrDefault(row.Id) ?? new WorkspaceSentTotals(0, 0);
            items.Add(new WorkspaceSummary(row.Id, row.Name, row.Description, row.PlanCode, row.Status, memberCount,
                await _transfers.GetWorkspaceActiveStorageBytesAsync(row.Id, cancellationToken),
                await _transfers.GetWorkspaceActiveTransferCountAsync(row.Id, cancellationToken), row.CreatedAtUtc,
                plan.Limits.StorageQuota, plan.Limits.IsActiveTransfersMaxInfinite() ? null : plan.Limits.ActiveTransfersMax,
                totals.Bytes, totals.Count, overrides.ToValues()));
        }

        return items;
    }

    private static bool IsGeneral(WorkspaceRow row) => string.Equals(row.Name, Workspace.GeneralName, StringComparison.Ordinal);
}
