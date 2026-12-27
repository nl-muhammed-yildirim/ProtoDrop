using MediatR;
using wa.domain.Transfers;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-03 (FR-040-6): reads the organization audit log, newest first, with keyset paging. OrgAdmin only (FR-040-3).</summary>
/// <param name="members">Membership port, for the admin check.</param>
/// <param name="audit">Audit log port.</param>
public sealed class QueryOrgAuditHandler(IOrgMemberStore members, IOrgAuditStore audit) : IRequestHandler<QueryOrgAuditQuery, QueryOrgAuditResult>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IOrgAuditStore _audit = audit;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">A filter is not valid.</exception>
    /// <exception cref="CursorFormatException">The cursor is not valid.</exception>
    public async Task<QueryOrgAuditResult> Handle(QueryOrgAuditQuery request, CancellationToken cancellationToken)
    {
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        var filter = OrgAuditFilter.Parse(request.Actor, request.Action, request.EntityType, request.From, request.To);
        (DateTime AtUtc, long Id)? after = string.IsNullOrEmpty(request.Cursor) ? null : OrgAuditCursor.Decode(request.Cursor);

        var rows = await _audit.GetPageAsync(request.OrgId, filter, after, request.Limit + 1, cancellationToken);
        if (rows.Count <= request.Limit) return new QueryOrgAuditResult(rows, null);

        var page = rows.Take(request.Limit).ToList();
        var last = page[^1];
        return new QueryOrgAuditResult(page, OrgAuditCursor.Encode(last.AtUtc, last.Id));
    }
}
