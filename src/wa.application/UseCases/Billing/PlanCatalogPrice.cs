namespace wa.application.UseCases.Billing;

/// <summary>Public price of a plan (US-066-01). Amounts are minor units; all amounts and the currency are null when the plan has no price (EC-066-1.1).</summary>
/// <param name="Currency">ISO 4217 currency code, or null without a price.</param>
/// <param name="Monthly">Monthly amount in minor units, or null.</param>
/// <param name="Annual">Annual amount in minor units, or null.</param>
/// <param name="PerSeatMonthly">Monthly price per seat in minor units, or null when the plan is not seat-priced (EC-066-1.2).</param>
/// <param name="BilledPer">Billing unit label: <see cref="PerSeat"/> when <paramref name="PerSeatMonthly"/> is set, otherwise <see cref="PerPlan"/>.</param>
public sealed record PlanCatalogPrice(string? Currency, long? Monthly, long? Annual, long? PerSeatMonthly, string BilledPer)
{
    /// <summary>The plan is billed as a whole.</summary>
    public const string PerPlan = "plan";

    /// <summary>The plan is billed per seat.</summary>
    public const string PerSeat = "seat";

    /// <summary>Gets the price of a plan that has none: every amount and the currency are null.</summary>
    public static PlanCatalogPrice None { get; } = new(null, null, null, null, PerPlan);
}
