using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Correlation;

namespace wa.application.UseCases.Sso;

/// <summary>Publishes the <c>sso.login</c> event and the <c>sso_login</c> telemetry of one SSO sign-in (D10). Shared by the callback and the D-44 link step.</summary>
internal static class SsoLoginEmitter
{
    /// <summary>Publishes <c>sso.login</c> with payload <c>{ orgSlug, userId, provider, jti }</c> (no email, no subject) and logs <c>sso_login</c>.</summary>
    /// <param name="events">Event publisher.</param>
    /// <param name="telemetry">Telemetry exit.</param>
    /// <param name="now">Time of the sign-in.</param>
    /// <param name="orgId">Organization id; the partition key in <c>n</c> form.</param>
    /// <param name="orgSlug">Organization slug.</param>
    /// <param name="userId">The signed-in account.</param>
    /// <param name="jti">The token id from the id_token; may be null.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the event is stored.</returns>
    internal static async Task EmitAsync(IEventPublisher events, WaTelemetryReporter telemetry, DateTime now, Guid orgId, string orgSlug, Guid userId, string? jti, CancellationToken ct)
    {
        await events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.SsoLogin,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = CorrelationGuid(),
            PartitionKey = orgId.ToString("n"),
            Payload = new { orgSlug, userId, provider = "entra", jti }
        }, ct);
        telemetry.SsoLogin(orgSlug);
    }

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
