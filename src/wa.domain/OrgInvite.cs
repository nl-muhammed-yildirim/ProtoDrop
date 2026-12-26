namespace wa.domain;

/// <summary>US-040-02 (D-42): organization invite constants.</summary>
public static class OrgInvite
{
    /// <summary>ORG_INVITE_DAYS (D-42): days an invite stays open.</summary>
    public const int ValidityDays = 7;

    /// <summary><see cref="ValidityDays"/> as a time span.</summary>
    public static readonly TimeSpan Validity = TimeSpan.FromDays(ValidityDays);

    /// <summary>JobRun key of the expiry timer (TA-6.1).</summary>
    public const string ExpireJobKey = "org-invite-expire";

    /// <summary>The instant an invite issued at <paramref name="nowUtc"/> ends.</summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns><paramref name="nowUtc"/> plus <see cref="Validity"/>.</returns>
    public static DateTime ExpiresAtUtc(DateTime nowUtc) => nowUtc + Validity;

    /// <summary>Marker key that remembers an invite email was sent.</summary>
    /// <param name="inviteId">The invite token id.</param>
    /// <returns>The <see cref="JobRun.JobKey"/> value.</returns>
    public static string EmailMarkerKey(Guid inviteId) => $"org-invite-email:{inviteId:n}";
}
