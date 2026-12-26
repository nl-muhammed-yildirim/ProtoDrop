using wa.application.Telemetry;
using wa.domain;
using wa.domain.Analytics;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-032-01 (AC-032-1, FR-032-3): records a Viewed audit entry. The signer page read (T-031-04 / T-031-01) calls it while the page renders.
/// The IP is stored only as an HMAC (TA-9.4) and the User-Agent only as a browser family.
/// </summary>
/// <param name="store">Audit persistence port.</param>
/// <param name="telemetry">Provides the keyed IP hash.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class DocumentAuditRecorder(IDocumentAuditStore store, WaTelemetryReporter telemetry, TimeProvider timeProvider)
{
    private readonly IDocumentAuditStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <summary>Records one view unless the recipient already viewed within 24 h.</summary>
    /// <param name="documentId">The viewed document.</param>
    /// <param name="recipient">The viewing signer; null for an anonymous view (EC-032-2).</param>
    /// <param name="clientIp">Raw client IP; null or empty stores no hash (EC-032-1).</param>
    /// <param name="userAgent">Raw User-Agent header.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when a row was written; <see langword="false"/> for a duplicate.</returns>
    public Task<bool> RecordViewAsync(Guid documentId, DocumentRecipient? recipient, string? clientIp, string? userAgent, CancellationToken ct)
    {
        var entry = AuditEntry.Viewed(
            documentId,
            recipient?.Id,
            recipient?.Address,
            string.IsNullOrEmpty(clientIp) ? null : _telemetry.IpSlot(clientIp),
            BrowserFamily.FromUserAgent(userAgent),
            _timeProvider.GetUtcNow().UtcDateTime);
        return _store.TryAddViewAsync(entry, recipient?.Id, ct);
    }
}
