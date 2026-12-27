using System.Globalization;
using System.Text.Json;
using MediatR;
using wa.application.Telemetry;
using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>
/// US-040-03 (FR-040-7): checks the row cap before any byte is written, records the export in the audit log (org.audit_exported), then hands back the rows.
/// The stream is bounded by the snapshot's highest id, so the export's own audit row is not part of the file.
/// </summary>
/// <param name="members">Membership port, for the admin check.</param>
/// <param name="audit">Audit log port.</param>
/// <param name="telemetry">Hashes the client IP and reports the export.</param>
/// <param name="time">Clock for the default file name.</param>
public sealed class ExportOrgAuditHandler(IOrgMemberStore members, IOrgAuditStore audit, WaTelemetryReporter telemetry, TimeProvider time) : IRequestHandler<ExportOrgAuditQuery, ExportOrgAuditResult>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IOrgAuditStore _audit = audit;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    /// <exception cref="OrganizationValidationException">A filter is not valid.</exception>
    /// <exception cref="OrgAuditExportTooLargeException">The filter matches more than <see cref="OrgAuditEntry.ExportMaxRows"/> rows.</exception>
    public async Task<ExportOrgAuditResult> Handle(ExportOrgAuditQuery request, CancellationToken cancellationToken)
    {
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        var filter = OrgAuditFilter.Parse(request.Actor, request.Action, request.EntityType, request.From, request.To);

        var snap = await _audit.SnapshotAsync(request.OrgId, filter, cancellationToken);
        if (snap.Count > OrgAuditEntry.ExportMaxRows) throw new OrgAuditExportTooLargeException(snap.Count);

        var details = JsonSerializer.Serialize(new { rows = snap.Count, from = filter.FromLabel, to = filter.ToLabel });
        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        await _audit.WriteAsync(
            new OrgAuditWrite(request.OrgId, request.UserId, OrgAuditEntry.AuditExportedAction, OrgAuditEntry.OrganizationEntityType, request.OrgId, ipHash, details),
            cancellationToken);
        _telemetry.OrgAuditExport(snap.Count);

        var today = _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var fileName = $"audit-{snap.Slug}-{filter.FromLabel ?? "start"}_{filter.ToLabel ?? today}.csv";
        return new ExportOrgAuditResult(fileName, snap.Count, _audit.StreamAsync(request.OrgId, filter, snap.MaxId, OrgAuditEntry.ExportMaxRows, cancellationToken));
    }
}
