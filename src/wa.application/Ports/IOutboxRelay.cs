namespace wa.application.Ports;

/// <summary>Re-sends outbox rows that never reached the broker, so a committed domain event is published at least once (TA-4.1.7).</summary>
public interface IOutboxRelay
{
    /// <summary>Re-sends unpublished outbox rows that are old enough to be no longer in flight.</summary>
    /// <param name="nowUtc">The current UTC instant; the age window of the rows is measured against it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>How many rows were published.</returns>
    Task<int> RelayAsync(DateTime nowUtc, CancellationToken cancellationToken);
}
