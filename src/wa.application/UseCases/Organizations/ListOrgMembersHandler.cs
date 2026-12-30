using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-02 (TA-4.2 #52): lists the members and open invites, active first, then invited, then left, each by email. OrgAdmin only.</summary>
/// <param name="members">Membership port.</param>
/// <param name="time">Clock.</param>
public sealed class ListOrgMembersHandler(IOrgMemberStore members, TimeProvider time) : IRequestHandler<ListOrgMembersQuery, IReadOnlyList<OrgMemberListItem>>
{
    private readonly IOrgMemberStore _members = members;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    public async Task<IReadOnlyList<OrgMemberListItem>> Handle(ListOrgMembersQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        var rows = await _members.ListAsync(request.OrgId, _time.GetUtcNow().UtcDateTime, cancellationToken);
        return rows.OrderBy(r => Rank(r.Status)).ThenBy(r => r.Email, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.UserId ?? r.InviteId).ToList();
    }

    private static int Rank(string status) => status switch
    {
        OrgMemberListStatus.Active => 0,
        OrgMemberListStatus.Invited => 1,
        _ => 2
    };
}
