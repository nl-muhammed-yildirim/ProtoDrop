namespace wa.application.UseCases.Organizations;

/// <summary>US-040-02 (TA-6.1): the DB surface of the f-org-invite-expire timer. Implemented in wa.infrastructure.Persistence.</summary>
public interface IOrgInviteExpiryStore
{
    /// <summary>Claims one run window; false when another instance holds it.</summary>
    /// <param name="windowStart">Start of the window; the claim key.</param>
    /// <param name="lockUntil">UTC instant the claim lock ends.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when this instance won the claim.</returns>
    Task<bool> TryClaimAsync(DateTime windowStart, DateTime lockUntil, CancellationToken ct);

    /// <summary>Closes every open invite whose end is before <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of invites closed.</returns>
    Task<int> CloseExpiredAsync(DateTime nowUtc, CancellationToken ct);

    /// <summary>Marks the claim finished.</summary>
    /// <param name="windowStart">Start of the claimed window.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    Task CompleteClaimAsync(DateTime windowStart, CancellationToken ct);
}
