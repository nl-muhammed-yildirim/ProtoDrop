namespace wa.application.UseCases.Organizations;

/// <summary>US-040-02: reads what the invite email needs about one invite. Implemented in wa.infrastructure.Persistence.</summary>
public interface IOrgInviteEmailStore
{
    /// <summary>Loads the invite with its organization.</summary>
    /// <param name="inviteId">The invite token row.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The context; null when the invite or organization row is missing.</returns>
    Task<OrgInviteEmailContext?> GetAsync(Guid inviteId, CancellationToken ct);
}

/// <summary>Everything the invite email needs.</summary>
/// <param name="Email">The invitee's address; PII (TA-9.4).</param>
/// <param name="OrgName">Organization name (user input).</param>
/// <param name="ExpiresAtUtc">UTC end of the invite.</param>
/// <param name="RedeemedAtUtc">UTC instant the invite was closed; null while open.</param>
/// <param name="InviterEmail">The inviting admin's address (suppression and unsubscribe are keyed to it); PII (TA-9.4); null when the audit row is missing.</param>
public sealed record OrgInviteEmailContext(string Email, string OrgName, DateTime ExpiresAtUtc, DateTime? RedeemedAtUtc, string? InviterEmail);
