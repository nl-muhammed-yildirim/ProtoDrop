using MediatR;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-030-04 (FR-030-7, AC-030-4, EC-030-4): voids a document in flight. Order: plan gate (403), id and owner gates (null = 404, no oracle),
/// repeat void (idempotent success), the pure <see cref="DocumentVoid.CanVoid"/> rule (409), then one store transaction.
/// Publishes <c>document.voided</c> after the commit; the email chain stops because a voided document is no longer in flight.
/// </summary>
/// <param name="store">Document persistence port.</param>
/// <param name="documents">Reads the document with its owner and signers.</param>
/// <param name="plan">Plan context of the current request.</param>
/// <param name="events">Publishes <c>document.voided</c>.</param>
/// <param name="telemetry">Telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class VoidDocumentHandler(
    IDocumentStore store,
    IDocumentSignerEmailStore documents,
    IPlanContextAccessor plan,
    IEventPublisher events,
    WaTelemetryReporter telemetry,
    TimeProvider time) : IRequestHandler<VoidDocumentCommand, VoidDocumentResult?>
{
    private readonly IDocumentStore _store = store;
    private readonly IDocumentSignerEmailStore _documents = documents;
    private readonly IPlanContextAccessor _plan = plan;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="DocumentForbiddenException">The plan does not include signing.</exception>
    /// <exception cref="SignStateChangedException">The document can no longer be voided.</exception>
    public async Task<VoidDocumentResult?> Handle(VoidDocumentCommand request, CancellationToken cancellationToken)
    {
        var planContext = await _plan.GetAsync(cancellationToken);
        if (!planContext.Features.Sign)
            throw new DocumentForbiddenException();

        if (!Guid.TryParse(request.Id, out var id)) return null;
        var doc = await _documents.GetAsync(id, cancellationToken);
        if (doc is null || doc.OwnerAppUserId != request.UserId) return null;

        if (doc.Status == DocumentStatus.Voided)
            return new VoidDocumentResult(id, doc.LinkId, false);
        if (!DocumentVoid.CanVoid(doc.Status, doc.Signers))
            throw new SignStateChangedException();

        var now = _time.GetUtcNow().UtcDateTime;
        var audit = AuditEntry.Voided(id, doc.OwnerEmail, now);
        var outcome = await _store.TryVoidAsync(new VoidAttempt(id, audit, now), cancellationToken);
        switch (outcome)
        {
            case VoidOutcome.StateChanged:
                throw new SignStateChangedException();
            case VoidOutcome.AlreadyVoided:
                return new VoidDocumentResult(id, doc.LinkId, false);
        }

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.DocumentVoided,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = AlbumCorrelation.Current(),
            PartitionKey = id.ToString("n"),
            Payload = new { documentId = id }
        }, cancellationToken);
        _telemetry.DocumentVoided(id);

        return new VoidDocumentResult(id, doc.LinkId, true);
    }
}
