namespace wa.application.UseCases.Sso;

/// <summary>Wire strings of <see cref="SsoMemberOutcome"/> in the <c>sso</c> query value, and the telemetry reason map (D10).</summary>
public static class SsoMemberOutcomeWire
{
    /// <summary>Maps the outcome to its wire string.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>One of <c>signed_in</c>, <c>link_required</c>, <c>link_conflict</c>, <c>not_entitled</c>, <c>not_in_group</c>, <c>bad_token</c>, <c>state_mismatch</c>, <c>upstream</c>, <c>unavailable</c>.</returns>
    public static string ToWire(SsoMemberOutcome outcome) => outcome switch
    {
        SsoMemberOutcome.SignedIn => "signed_in",
        SsoMemberOutcome.LinkRequired => "link_required",
        SsoMemberOutcome.LinkConflict => "link_conflict",
        SsoMemberOutcome.NotEntitled => "not_entitled",
        SsoMemberOutcome.NotInGroup => "not_in_group",
        SsoMemberOutcome.BadToken => "bad_token",
        SsoMemberOutcome.StateMismatch => "state_mismatch",
        SsoMemberOutcome.Upstream => "upstream",
        SsoMemberOutcome.Unavailable => "unavailable",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };

    /// <summary>Maps the outcome to the closed <c>sso_login_failed</c> reason set <c>bad_token | state_mismatch | not_entitled | upstream</c>.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>The reason, or null when the outcome emits no failure telemetry (signed in, link required, unavailable).</returns>
    public static string? TelemetryReason(SsoMemberOutcome outcome) => outcome switch
    {
        SsoMemberOutcome.BadToken => "bad_token",
        SsoMemberOutcome.StateMismatch => "state_mismatch",
        SsoMemberOutcome.Upstream => "upstream",
        SsoMemberOutcome.NotEntitled or SsoMemberOutcome.LinkConflict or SsoMemberOutcome.NotInGroup => "not_entitled",
        _ => null,
    };
}
