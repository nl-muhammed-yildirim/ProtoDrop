namespace wa.application.UseCases.Sso;

/// <summary>The required-group check of a member SSO sign-in (US-038-05, FR-038-4). Pure; the IdP's group values are never stored or logged.</summary>
public static class SsoGroupEntitlement
{
    /// <summary>Checks the identity's groups against the group the organization requires.</summary>
    /// <param name="requiredGroup">The required group; null or empty means the whole tenant may sign in.</param>
    /// <param name="identity">The validated identity.</param>
    /// <returns>Null when the person may sign in; otherwise the reason for the refusal.</returns>
    public static SsoGroupDenial? Check(string? requiredGroup, OidcIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (string.IsNullOrEmpty(requiredGroup)) return null;
        if (identity.GroupsOverage) return SsoGroupDenial.Overage;
        if (identity.Groups is null) return SsoGroupDenial.ClaimMissing;
        foreach (var value in identity.Groups)
        {
            if (string.Equals(value?.Trim(), requiredGroup, StringComparison.OrdinalIgnoreCase)) return null;
        }

        return SsoGroupDenial.NoMatch;
    }

    /// <summary>Maps a denial to the reason written to the audit row.</summary>
    /// <param name="denial">The denial.</param>
    /// <returns>One of <c>claim_missing</c>, <c>overage</c>, <c>no_match</c>.</returns>
    public static string AuditReason(SsoGroupDenial denial) => denial switch
    {
        SsoGroupDenial.ClaimMissing => "claim_missing",
        SsoGroupDenial.Overage => "overage",
        SsoGroupDenial.NoMatch => "no_match",
        _ => throw new ArgumentOutOfRangeException(nameof(denial)),
    };
}
