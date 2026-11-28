using System.Globalization;
using MediatR;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Correlation;
using wa.domain.Telemetry;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-025-01 (FR-025-1/2/4/5): creates a collection. US-025-04: optional due date, initial status from <see cref="CollectionLifecycle"/>. Order: plan gate, validation, LinkId mint (one retry on collision),
/// save, <c>collection.created</c> event, <c>collection_created</c> telemetry. The plan check runs before validation so a
/// Free user never sees field errors. A field-setup toggle the request omits takes its FR-025-1 default here (US-025-03), the single place defaults live.
/// </summary>
/// <param name="store">Persistence port for collections.</param>
/// <param name="plan">Plan context of the current request.</param>
/// <param name="events">Publishes the <c>collection.created</c> event.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class CreateCollectionHandler(ICollectionStore store, IPlanContextAccessor plan, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<CreateCollectionCommand, CreateCollectionResult>
{
    private readonly ICollectionStore _store = store;
    private readonly IPlanContextAccessor _plan = plan;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="CollectionForbiddenException">The plan (or the global gate) does not include Collect.</exception>
    /// <exception cref="CollectionValidationException">The title, description or due date is invalid.</exception>
    /// <exception cref="InvalidOperationException">The LinkId collided twice in a row.</exception>
    public async Task<CreateCollectionResult> Handle(CreateCollectionCommand request, CancellationToken cancellationToken)
    {
        if (!(await _plan.GetAsync(cancellationToken)).Features.Collect)
            throw new CollectionForbiddenException();

        var title = CollectionText.NormalizeTitle(request.Title);
        if (title.Length == 0) throw CollectionValidationException.ForTitleRequired();
        if (title.Length > Collection.TitleMaxLength) throw CollectionValidationException.ForTitleTooLong();

        var description = CollectionText.NormalizeDescription(request.Description);
        if (description is not null && description.Length > Collection.DescriptionMaxLength)
            throw CollectionValidationException.ForDescriptionTooLong();

        var dueAtUtc = ParseDueAt(request.DueAt);

        // FR-025-2 / TA-9.6: mint; on collision mint once more; a second collision is a 500 (same rule as ResendTransferHandler).
        var linkId = LinkId.Mint();
        if (await _store.LinkIdExistsAsync(linkId.Value, cancellationToken))
        {
            linkId = LinkId.Mint();
            if (await _store.LinkIdExistsAsync(linkId.Value, cancellationToken))
                throw new InvalidOperationException($"Collection LinkId collision after retry: {linkId.Value}");
        }

        var now = _time.GetUtcNow().UtcDateTime;
        var collection = new Collection
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = request.OwnerAppUserId,
            Title = title,
            Description = description,
            DueAtUtc = dueAtUtc,
            Status = CollectionLifecycle.InitialStatus(dueAtUtc, now),
            LinkId = linkId.Value,
            CreatedAtUtc = now,
            RequireName = request.RequireName ?? Collection.DefaultRequireName,
            RequireEmail = request.RequireEmail ?? Collection.DefaultRequireEmail,
            RequireFiles = request.RequireFiles ?? Collection.DefaultRequireFiles
        };
        await _store.AddAsync(collection, cancellationToken);

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.CollectionCreated,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = GetCorrelationGuid(),
            PartitionKey = collection.Id.ToString("n"),
            Payload = new { collectionId = collection.Id, linkId = collection.LinkId, ownerId = collection.OwnerAppUserId }
        }, cancellationToken);

        _telemetry.LogEvent(TelemetryEvents.CollectionCreated);

        return new CreateCollectionResult(collection.Id, collection.LinkId, collection.Title, collection.Description, collection.Status, collection.CreatedAtUtc,
            collection.RequireName, collection.RequireEmail, collection.RequireFiles, collection.DueAtUtc);
    }

    /// <summary>Parses the optional ISO-8601 due instant; an offset-less value is read as UTC (D-24: the SPA always sends an instant).</summary>
    /// <param name="raw">The raw <c>dueAt</c> from the request; null means no due date.</param>
    /// <returns>The UTC due instant, or null when none was given.</returns>
    /// <exception cref="CollectionValidationException">The value is not a parseable date-time.</exception>
    private static DateTime? ParseDueAt(string? raw)
    {
        if (raw is null) return null;
        if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            throw CollectionValidationException.ForDueAtInvalid();
        return parsed.UtcDateTime;
    }

    /// <summary>Derives the correlation Guid from the W3C trace-id; falls back to a fresh Guid outside a request (same as DeleteTransferHandler).</summary>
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
