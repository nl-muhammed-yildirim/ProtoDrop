namespace wa.application.UseCases.Sso;

/// <summary>Wire strings of <see cref="SsoTestOutcome"/> in the result page query.</summary>
public static class SsoTestOutcomeWire
{
    /// <summary>Maps the outcome to its wire string: <c>ok</c>, <c>bad_token</c>, <c>state_mismatch</c> or <c>upstream</c>.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>The wire string.</returns>
    public static string ToWire(SsoTestOutcome outcome) => outcome switch
    {
        SsoTestOutcome.Ok => "ok",
        SsoTestOutcome.BadToken => "bad_token",
        SsoTestOutcome.StateMismatch => "state_mismatch",
        SsoTestOutcome.Upstream => "upstream",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };
}
