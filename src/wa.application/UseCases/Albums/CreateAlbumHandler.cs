using MediatR;
using Microsoft.AspNetCore.Identity;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Correlation;
using wa.domain.Telemetry;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-034-01 (FR-034, AC-034-1..4): creates a shared album. Order: plan gate, title and size validation, LinkId mint (one retry on collision),
/// password hash, save, <c>album.created</c> event, <c>album_created</c> telemetry. The plan check runs before validation so a Free user never sees field errors.
/// </summary>
/// <param name="store">Persistence port for albums.</param>
/// <param name="plan">Plan context of the current request.</param>
/// <param name="events">Publishes the <c>album.created</c> event.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class CreateAlbumHandler(IAlbumStore store, IPlanContextAccessor plan, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<CreateAlbumCommand, CreateAlbumResult>
{
    private readonly IAlbumStore _store = store;
    private readonly IPlanContextAccessor _plan = plan;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="AlbumForbiddenException">The plan does not include albums.</exception>
    /// <exception cref="AlbumValidationException">The title or the size cap is invalid.</exception>
    /// <exception cref="InvalidOperationException">The LinkId collided twice in a row.</exception>
    public async Task<CreateAlbumResult> Handle(CreateAlbumCommand request, CancellationToken cancellationToken)
    {
        var planContext = await _plan.GetAsync(cancellationToken);
        if (!planContext.Features.Albums)
            throw new AlbumForbiddenException();

        var title = CollectionText.NormalizeTitle(request.Title);
        if (title.Length == 0) throw AlbumValidationException.ForTitleRequired();
        if (title.Length > Album.TitleMaxLength) throw AlbumValidationException.ForTitleTooLong();

        // AC-034-4: a present cap must fit 1..plan storage quota; null stays null and means "the plan quota" (read at enforcement time).
        if (request.MaxSizeBytes is { } max && (max < 1 || max > planContext.Limits.StorageQuota))
            throw AlbumValidationException.ForMaxSizeOutOfRange();

        // TA-3.2 / TA-9.6: mint; on collision mint once more; a second collision is a 500 (same rule as CreateCollectionHandler).
        var linkId = LinkId.Mint();
        if (await _store.LinkIdExistsAsync(linkId.Value, cancellationToken))
        {
            linkId = LinkId.Mint();
            if (await _store.LinkIdExistsAsync(linkId.Value, cancellationToken))
                throw new InvalidOperationException($"Album LinkId collision after retry: {linkId.Value}");
        }

        var now = _time.GetUtcNow().UtcDateTime;
        var album = new Album
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = request.OwnerAppUserId,
            Title = title,
            MaxSizeBytes = request.MaxSizeBytes,
            Status = AlbumStatus.Active,
            LinkId = linkId.Value,
            CreatedAtUtc = now
        };

        // AC-034-3 / TA-9.1: PBKDF2 via PasswordHasher<string>, keyed by the album id like transfers; null or empty password stores no hash.
        if (!string.IsNullOrEmpty(request.Password))
            album.PasswordHash = new PasswordHasher<string>().HashPassword(album.Id.ToString("n"), request.Password);

        await _store.AddAsync(album, cancellationToken);

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.AlbumCreated,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = GetCorrelationGuid(),
            PartitionKey = album.Id.ToString("n"),
            Payload = new { albumId = album.Id, linkId = album.LinkId, ownerId = album.OwnerAppUserId }
        }, cancellationToken);

        _telemetry.LogEvent(TelemetryEvents.AlbumCreated);

        return new CreateAlbumResult(album.Id, album.LinkId, album.Title, album.Status, album.MaxSizeBytes, album.PasswordHash is not null, album.CreatedAtUtc);
    }

    /// <summary>Derives the correlation Guid from the W3C trace-id; falls back to a fresh Guid outside a request (same as CreateCollectionHandler).</summary>
    private static Guid GetCorrelationGuid()
    {
        var traceId = CorrelationContext.CurrentRequest?.TraceId;
        if (traceId is not null && traceId.Length == 32)
        {
            var hex = traceId.Replace("-", "");
            if (hex.Length == 32 && hex.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return new Guid(hex);
        }
        return Guid.NewGuid();
    }
}
