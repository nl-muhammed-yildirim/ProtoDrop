using MediatR;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-035-01 (FR-035-1): publishes one <c>album.invited</c> event for the owner's typed addresses so f-email sends one email per address.
/// Open or closed albums both work (closed means closed to uploads). The owner's own address is allowed (EC-035-1).
/// </summary>
/// <param name="store">Persistence port.</param>
/// <param name="ownerLimits">Resolves the owner's plan limits (MAX_EMAILS).</param>
/// <param name="events">Publishes the event.</param>
/// <param name="telemetry">Reporter for <c>album_shared</c>.</param>
/// <param name="time">Clock source.</param>
public sealed class InviteToAlbumHandler(IAlbumContributionStore store, IOwnerPlanLimits ownerLimits, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<InviteToAlbumCommand, InviteToAlbumResult>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="AlbumValidationException">The list is empty, has an invalid address, or is longer than MAX_EMAILS.</exception>
    /// <exception cref="AlbumContributionException">The album is unknown or not the user's.</exception>
    public async Task<InviteToAlbumResult> Handle(InviteToAlbumCommand request, CancellationToken cancellationToken)
    {
        var emails = AlbumInviteAddresses.Normalize(request.Emails);
        var album = await AlbumContributionAccess.OwnedAsync(_store, request.AlbumId, request.OwnerId, cancellationToken);
        var limits = await _ownerLimits.ForOwnerAsync(album.OwnerAppUserId, cancellationToken);
        if (emails.Count > limits.MaxEmails) throw AlbumValidationException.ForTooManyEmails(limits.MaxEmails); // inclusive cap (TA-3.4)

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.AlbumInvited,
            Version = 1,
            OccurredAtUtc = _time.GetUtcNow().UtcDateTime,
            CorrelationId = AlbumCorrelation.Current(),
            PartitionKey = album.Id.ToString("n"),
            Payload = new { albumId = album.Id, emails = emails.ToArray() }
        }, cancellationToken);
        _telemetry.LogEvent(TelemetryEvents.AlbumShared);
        return new InviteToAlbumResult(album.Id, emails.Count);
    }
}
