using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Reads one page of the organization audit log (US-040-03, endpoint 56).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
/// <param name="Actor">Filter: user id, email, <c>system</c> or <c>scim:{slug}</c>. PII (TA-9.4).</param>
/// <param name="Action">Filter: action prefix.</param>
/// <param name="EntityType">Filter: exact entity type.</param>
/// <param name="From">Filter: lower bound.</param>
/// <param name="To">Filter: upper bound.</param>
/// <param name="Cursor">Cursor of the previous page, if any.</param>
/// <param name="Limit">Page size, 1 to <see cref="wa.domain.OrgAuditEntry.PageSize"/>.</param>
public sealed record QueryOrgAuditQuery(Guid OrgId, Guid UserId, string? Actor, string? Action, string? EntityType, string? From, string? To, string? Cursor, int Limit) : IRequest<QueryOrgAuditResult>;

/// <summary>One page of audit rows.</summary>
/// <param name="Items">The rows, newest first.</param>
/// <param name="NextCursor">Cursor of the next page; null on the last page.</param>
public sealed record QueryOrgAuditResult(IReadOnlyList<OrgAuditRow> Items, string? NextCursor);
