using MediatR;
using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-04 (FR-036-6, AC-036-4): the owner closes or re-opens an album. Links are not revoked: a closed album only refuses
/// contributor uploads (<c>AlbumContributionAccess.ForUploadAsync</c>), so a re-open brings the same links back. The owner may still upload.
/// Same status = no-op (no write, no event).
/// </summary>
/// <param name="store">Persistence port.</param>
/// <param name="events">Publishes the event.</param>
/// <param name="time">Clock source.</param>
public sealed class SetAlbumStatusHandler(IAlbumContributionStore store, IEventPublisher events, TimeProvider time)
    : IRequestHandler<SetAlbumStatusCommand, SetAlbumStatusResult>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="AlbumValidationException">The status is not <c>active</c> or <c>closed</c>.</exception>
    /// <exception cref="AlbumContributionException">Unknown album, or not the owner's.</exception>
    public async Task<SetAlbumStatusResult> Handle(SetAlbumStatusCommand request, CancellationToken cancellationToken)
    {
        var to = AlbumStatus.FromWireName(request.Status) ?? throw AlbumValidationException.ForStatusInvalid();
        var from = await _store.SetStatusAsync(request.AlbumId, request.OwnerId, to, cancellationToken)
            ?? throw AlbumContributionException.For(AlbumContributionReason.NotFound);
        if (from == to) return new SetAlbumStatusResult(request.AlbumId, to); // no-op: no event

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.AlbumStatusChanged,
            Version = 1,
            OccurredAtUtc = _time.GetUtcNow().UtcDateTime,
            CorrelationId = AlbumCorrelation.Current(),
            PartitionKey = request.AlbumId.ToString("n"),
            Payload = new { albumId = request.AlbumId, from = AlbumStatus.WireName(from), to = AlbumStatus.WireName(to) }
        }, cancellationToken);
        return new SetAlbumStatusResult(request.AlbumId, to);
    }
}
