namespace wa.application.Ports;

/// <summary>A stored idempotency entry: the HTTP response to replay on duplicate requests, or the pending claim of a request that is still running (TA-4.1.5).</summary>
/// <param name="Key">The client-supplied idempotency key.</param>
/// <param name="ResultJson">Serialized response body to replay; <see langword="null"/> while the first request is still running (pending claim).</param>
/// <param name="StatusCode">HTTP status code to replay.</param>
/// <param name="ExpiresAtUtc">UTC instant after which the entry is ignored (24 h after creation, TA-4.1.5).</param>
/// <param name="CreatedAtUtc">UTC instant the entry was written; a pending claim older than the takeover limit may be taken over.</param>
public sealed record IdempotencyEntry(string Key, string? ResultJson, int StatusCode, DateTime ExpiresAtUtc, DateTime CreatedAtUtc)
{
    /// <summary>Gets a value indicating whether the first request is still running (no result stored yet).</summary>
    public bool IsPending => ResultJson is null;
}
