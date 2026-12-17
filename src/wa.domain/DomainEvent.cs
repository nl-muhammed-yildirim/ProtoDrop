using System.Text.Json;
using wa.domain.Privacy;

namespace wa.domain;

/// <summary>An outbox row holding a published domain event (T-006b). TA-3.2: dbo.DomainEvents — new migration per golden rule 4.</summary>
public class DomainEvent
{
    /// <summary>The envelope's EventId — Service Bus MessageId; broker-level dedup identity (TA-5.1).</summary>
    public Guid EventId { get; set; }

    /// <summary>TA-5.3 wire name, e.g. "transfer.created".</summary>
    public string EventType { get; set; } = null!;

    /// <summary>The exact TA-5.2 serialized envelope (single source of truth for re-publish).</summary>
    [Pii]
    public string EnvelopeJson { get; set; } = null!;

    /// <summary>Correlation id of the request that raised the event, so consumers can continue the same trace (TA-10.1).</summary>
    public Guid CorrelationId { get; set; }

    /// <summary>Optional Service Bus partition/session key that keeps related events ordered (for example the transfer id, or the email for auth/billing events per TA-5.2, which makes it PII).</summary>
    [Pii]
    public string? PartitionKey { get; set; }

    /// <summary>UTC instant the domain fact happened (the envelope time, not the publish time).</summary>
    public DateTime OccurredAtUtc { get; set; }

    /// <summary>false until a successful publish to the broker; re-publish picks up unpublished rows (EC-054-1).</summary>
    public bool IsPublished { get; set; }

    /// <summary>UTC instant the outbox row was written.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>
    /// Builds the outbox row for an envelope: the one place that serializes an envelope into a row (AC-054-2: the row and the wire payload share
    /// this exact byte shape). The row starts unpublished (TA-4.1.7).
    /// </summary>
    /// <param name="envelope">The TA-5.2 envelope to persist.</param>
    /// <param name="createdAtUtc">UTC instant the outbox row is written.</param>
    /// <returns>An unpublished outbox row for the envelope.</returns>
    public static DomainEvent FromEnvelope(EventEnvelope envelope, DateTime createdAtUtc) => new()
    {
        EventId = envelope.EventId,
        EventType = EventTypeConverter.WireName(envelope.Type), // TA-5.3 wire name — direct lookup, no serialization round-trip
        EnvelopeJson = JsonSerializer.Serialize(envelope),
        CorrelationId = envelope.CorrelationId,
        PartitionKey = envelope.PartitionKey,
        OccurredAtUtc = envelope.OccurredAtUtc,
        IsPublished = false,
        CreatedAtUtc = createdAtUtc
    };
}
