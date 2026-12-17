namespace wa.application.Ports;

/// <summary>
/// T-002-02 (TA-4.1.5): generic idempotency storage port — the middleware reads/writes HTTP response
/// bodies + status codes keyed by the client-supplied Idempotency-Key header. No transfer-specific logic.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>Looks up the stored response (or the pending claim) for an idempotency key.</summary>
    /// <param name="key">Client-supplied <c>Idempotency-Key</c> header value.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The stored entry (completed or pending), or <see langword="null"/> when the key was never seen.</returns>
    Task<IdempotencyEntry?> FindAsync(string key, CancellationToken ct);
    /// <summary>Completes the key: stores the response of a first request so that a repeated request with the same key can replay it (update-or-insert).</summary>
    /// <param name="key">Client-supplied <c>Idempotency-Key</c> header value.</param>
    /// <param name="resultJson">Serialized response body to replay.</param>
    /// <param name="statusCode">HTTP status code to replay.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    Task SaveAsync(string key, string resultJson, int statusCode, CancellationToken ct);

    /// <summary>
    /// Claims the key for the request that is about to run (TA-4.1.5): the primary key on the key is the lock.
    /// </summary>
    /// <param name="key">Client-supplied <c>Idempotency-Key</c> header value.</param>
    /// <param name="seen">The entry the caller just read, or <see langword="null"/> when there was none. With an entry, the claim only succeeds while that exact row is still there, and is pending (stale) or expired.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when this caller now holds the pending claim; <see langword="false"/> when another request got it first.</returns>
    Task<bool> TryClaimAsync(string key, IdempotencyEntry? seen, CancellationToken ct);

    /// <summary>Releases a pending claim so that a retry can run again; a completed row is never deleted.</summary>
    /// <param name="key">Client-supplied <c>Idempotency-Key</c> header value.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    Task ReleaseAsync(string key, CancellationToken ct);
}
