using wa.domain;

namespace wa.application.Limits;

/// <summary>US-020-01 (FR-020-1): the one answer to "what plan is this request on" — code, limits and features resolved together.</summary>
/// <param name="PlanCode">Code of the effective plan.</param>
/// <param name="Limits">Effective limits for that plan, including admin flag overrides.</param>
/// <param name="Features">Effective feature toggles for that plan, after the global gates.</param>
public sealed record PlanContext(string PlanCode, LimitsRecord Limits, PlanFeatures Features)
{
    /// <summary>US-043-02 (EC-043-5): true when a workspace override sets a limit to 0; send handlers refuse new sends.</summary>
    public bool SendsDisabled { get; init; }
}
