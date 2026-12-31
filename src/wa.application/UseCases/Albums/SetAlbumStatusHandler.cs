using MediatR;
using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-04 (FR-036-6, AC-036-4): the owner closes or re-opens an album. Links are not revoked: a closed album only refuses
/// contributor uploads (<c>AlbumContributionAccess.ForUploadAsync</c>), so a re-open brings the same links back. The owner may still upload.
/// Same status = no-op (no write, no event).
/// T-036-02-02: the body may also carry <c>coverItemId</c>; the cover is checked and stored first, so a refused cover changes nothing. A status-only body leaves the cover;
/// a cover-only body answers the current status; a cover change publishes no event.
/// A combined body (cover plus status) is NOT atomic: the cover commits in its own transaction before the status write, so a later non-validation status write failure leaves the cover changed.
/// Refusals checked up front (bad status, bad cover id, foreign item, non-owner) still leave nothing changed.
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
    /// <exception cref="AlbumValidationException">The status is not <c>active</c> or <c>closed</c>, the cover id is malformed, or the cover item is not in this album.</exception>
    /// <exception cref="AlbumContributionException">Unknown album, or not the owner's.</exception>
    public async Task<SetAlbumStatusResult> Handle(SetAlbumStatusCommand request, CancellationToken cancellationToken)
    {
        byte? to = null;
        if (request.Status is not null || request.CoverItemId is null)
            to = AlbumStatus.FromWireName(request.Status) ?? throw AlbumValidationException.ForStatusInvalid();
        Guid? coverItem = null;
        if (request.CoverItemId is not null)
            coverItem = Guid.TryParse(request.CoverItemId, out var parsed) && parsed != Guid.Empty ? parsed : throw AlbumValidationException.ForCoverItemInvalid();

        // The cover is checked and stored first: a refused cover leaves the status untouched too (nothing changes).
        if (coverItem is { } itemId)
        {
            var outcome = await _store.SetCoverAsync(request.AlbumId, request.OwnerId, itemId, cancellationToken);
            if (outcome == AlbumCoverOutcome.NotFound) throw AlbumContributionException.For(AlbumContributionReason.NotFound);
            if (outcome == AlbumCoverOutcome.NotInAlbum) throw AlbumValidationException.ForCoverItemInvalid();
        }

        if (to is not { } target)
        {
            var album = await AlbumContributionAccess.OwnedAsync(_store, request.AlbumId, request.OwnerId, cancellationToken);
            return new SetAlbumStatusResult(request.AlbumId, album.Status);
        }

        var from = await _store.SetStatusAsync(request.AlbumId, request.OwnerId, target, cancellationToken)
            ?? throw AlbumContributionException.For(AlbumContributionReason.NotFound);
        if (from == target) return new SetAlbumStatusResult(request.AlbumId, target); // no-op: no event

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.AlbumStatusChanged,
            Version = 1,
            OccurredAtUtc = _time.GetUtcNow().UtcDateTime,
            CorrelationId = AlbumCorrelation.Current(),
            PartitionKey = request.AlbumId.ToString("n"),
            Payload = new { albumId = request.AlbumId, from = AlbumStatus.WireName(from), to = AlbumStatus.WireName(target) }
        }, cancellationToken);
        return new SetAlbumStatusResult(request.AlbumId, target);
    }
}
