using System.Text;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.infrastructure.Events;

/// <summary>
/// Service Bus adapter for <see cref="IEventPublisher"/> (T-054-03). Publishes to topic <c>core</c> with
/// MessageId = EventId — broker-level dedup by that identity (FR-054-4, TA-5.1); the topic itself is created in
/// infra, not in code at M0. On publish failure the outbox row stays unpublished and PUBLISH_FAILED is logged
/// — no silent drop (EC-054-1). TA-4.1.7: at least once — a use case may commit the outbox row in its own transaction (transfer.created),
/// in which case <see cref="PublishAsync"/> reuses that row instead of inserting a second one, and <see cref="RelayAsync"/> (the f-expire outbox sub-step)
/// re-sends rows that stayed unpublished. <b>Assumes a non-empty connection string</b>: Program.cs selects this adapter only when <c>Wa:ServiceBus:ConnectionString</c> is present, so the ctor input is guaranteed non-null in production (a direct construction with a missing key throws from the ServiceBusClient ctor at publish time — acceptable for M0).
/// </summary>
public sealed partial class SbEventPublisher : IEventPublisher, IOutboxRelay
{
    private const string TopicName = "core";

    /// <summary>Publish timeout (TA-4.1.7).</summary>
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Rows younger than this may still be in flight in their own request, so the relay leaves them alone.</summary>
    private static readonly TimeSpan RelayMinAge = TimeSpan.FromMinutes(2);

    /// <summary>Rows older than this are not re-sent (late mails for dead transfers); bounds the first deployment.</summary>
    private static readonly TimeSpan RelayHorizon = TimeSpan.FromHours(24);

    private const int RelayBatchSize = 500;

    private readonly string _connectionString;
    private readonly ILogger<SbEventPublisher> _logger;
    private readonly IDbContextFactory<WaDbContext> _dbFactory;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new instance of the <see cref="SbEventPublisher"/> class.</summary>
    /// <param name="configuration">Configuration source; supplies the Service Bus connection string.</param>
    /// <param name="logger">Logger for publish failures (the row stays unpublished for re-publish).</param>
    /// <param name="dbFactory">Factory for the database context that holds the outbox table.</param>
    /// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
    public SbEventPublisher(IConfiguration configuration, ILogger<SbEventPublisher> logger, IDbContextFactory<WaDbContext> dbFactory, TimeProvider timeProvider)
    {
        // Cached for publish-time use. DI selects this adapter only when the key exists (Program.cs), so production never sees a null here; direct constructions with an empty config throw at publish time from the ServiceBusClient ctor — OutboxRetryTests relies on that path.
        _connectionString = configuration["Wa:ServiceBus:ConnectionString"]!;
        _logger = logger;
        _dbFactory = dbFactory;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        // A use case may already have committed the row in its own transaction (TA-4.1.7): reuse it, never insert a second one.
        var row = await db.Set<DomainEvent>().FirstOrDefaultAsync(e => e.EventId == envelope.EventId, cancellationToken);
        if (row is null)
        {
            row = DomainEvent.FromEnvelope(envelope, _timeProvider.GetUtcNow().UtcDateTime);
            db.Set<DomainEvent>().Add(row);
            await db.SaveChangesAsync(cancellationToken); // outbox row committed
        }
        else if (row.IsPublished)
        {
            return new DomainEventRecord { EventId = envelope.EventId, IsPublished = true };
        }

        try
        {
            await using var client = new ServiceBusClient(_connectionString);
            await using var sender = client.CreateSender(TopicName);
            await SendAsync(sender, row.EnvelopeJson, row.EventId, row.PartitionKey, cancellationToken);
            row.IsPublished = true;
        }
        catch (Exception ex)
        {
            // Row stays unpublished — the relay picks it up (TA-4.1.7). This log line is the M0 alert path.
            LogPublishFailed(_logger, ex, envelope.EventId, row.EventType);
        }

        await db.SaveChangesAsync(cancellationToken); // persist the publish flag; no-op save when it stayed false
        return new DomainEventRecord { EventId = envelope.EventId, IsPublished = row.IsPublished };
    }

    /// <inheritdoc />
    public async Task<int> RelayAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var newest = nowUtc - RelayMinAge;
        var oldest = nowUtc - RelayHorizon;
        var rows = await db.Set<DomainEvent>()
            .Where(e => !e.IsPublished && e.CreatedAtUtc <= newest && e.CreatedAtUtc >= oldest)
            .OrderBy(e => e.CreatedAtUtc)
            .Take(RelayBatchSize)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
            return 0;

        var published = 0;
        DomainEvent? current = null;
        try
        {
            await using var client = new ServiceBusClient(_connectionString);
            await using var sender = client.CreateSender(TopicName);
            foreach (var row in rows)
            {
                current = row;
                await SendAsync(sender, row.EnvelopeJson, row.EventId, row.PartitionKey, cancellationToken);
                row.IsPublished = true;
                await db.SaveChangesAsync(cancellationToken);
                published++;
            }
        }
        catch (Exception ex)
        {
            // Broker down (or a row failed): stop here, the next run retries the rest.
            LogRelayFailed(_logger, ex, current?.EventId ?? Guid.Empty, current?.EventType ?? string.Empty);
        }

        return published;
    }

    private static async Task SendAsync(ServiceBusSender sender, string envelopeJson, Guid eventId, string? partitionKey, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(PublishTimeout);
        var message = new ServiceBusMessage(Encoding.UTF8.GetBytes(envelopeJson)) { MessageId = eventId.ToString() };
        if (!string.IsNullOrEmpty(partitionKey))
            message.PartitionKey = partitionKey; // broker-side per-partition order (EC-054-2)
        await sender.SendMessageAsync(message, cts.Token);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "PUBLISH_FAILED eventId={EventId} eventType={EventType}")]
    private static partial void LogPublishFailed(ILogger logger, Exception exception, Guid eventId, string eventType);

    [LoggerMessage(Level = LogLevel.Error, Message = "OUTBOX_RELAY_FAILED eventId={EventId} eventType={EventType}")]
    private static partial void LogRelayFailed(ILogger logger, Exception exception, Guid eventId, string eventType);
}
