using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>Exports the filtered audit log as CSV (US-040-03, endpoint 57).</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="UserId">The session user; must be an active OrgAdmin.</param>
/// <param name="Actor">Filter: user id, email, <c>system</c> or <c>scim:{slug}</c>. PII (TA-9.4).</param>
/// <param name="Action">Filter: action prefix.</param>
/// <param name="EntityType">Filter: exact entity type.</param>
/// <param name="From">Filter: lower bound.</param>
/// <param name="To">Filter: upper bound.</param>
/// <param name="ClientIp">Raw client IP; only its HMAC reaches the audit row (TA-9.4).</param>
public sealed record ExportOrgAuditQuery(Guid OrgId, Guid UserId, string? Actor, string? Action, string? EntityType, string? From, string? To, string? ClientIp) : IRequest<ExportOrgAuditResult>;

/// <summary>The export to stream.</summary>
/// <param name="FileName">Suggested download file name.</param>
/// <param name="Rows">Number of rows the stream holds.</param>
/// <param name="Stream">The rows, read lazily.</param>
public sealed record ExportOrgAuditResult(string FileName, long Rows, IAsyncEnumerable<OrgAuditRow> Stream);
