using wa.application.Ports;
using wa.domain;
using wa.domain.Correlation;

namespace wa.application.UseCases.Scim;

/// <summary>Publishes the <c>scim.user_synced</c> event of one SCIM change (D6). The payload holds ids and the action only, never an email.</summary>
internal static class ScimUserSyncedEmitter
{
    /// <summary>Publishes <c>scim.user_synced</c> with payload <c>{ orgId, userId, action }</c>.</summary>
    /// <param name="events">Event publisher.</param>
    /// <param name="now">Time of the change.</param>
    /// <param name="orgId">Organization id; the partition key in <c>n</c> form.</param>
    /// <param name="scimId">The SCIM resource id.</param>
    /// <param name="action">One of the <see cref="wa.domain.Scim.ScimProtocol"/> action names.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the event is stored.</returns>
    internal static Task EmitAsync(IEventPublisher events, DateTime now, Guid orgId, Guid scimId, string action, CancellationToken ct) =>
        events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.ScimUserSynced,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = CorrelationGuid(),
            PartitionKey = orgId.ToString("n"),
            Payload = new { orgId, userId = scimId, action }
        }, ct);

    private static Guid CorrelationGuid()
    {
        var traceId = CorrelationContext.CurrentRequest?.TraceId;
        if (traceId is not null && traceId.Length == 32)
        {
            var hex = traceId.Replace("-", "", StringComparison.Ordinal);
            if (hex.Length == 32 && hex.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return new Guid(hex);
        }
        return Guid.NewGuid();
    }
}
