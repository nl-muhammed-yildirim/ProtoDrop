namespace wa.application.UseCases.Billing;

/// <summary>One plan of the public catalogue (US-066-01). Carries no Stripe id and no user data (AC-066-1.3).</summary>
/// <param name="Code">Stable plan code, for example <c>free</c>.</param>
/// <param name="Name">Display name of the plan.</param>
/// <param name="Price">Prices read through the plan price reader.</param>
/// <param name="Limits">Effective limits from the Limits Registry.</param>
public sealed record PlanCatalogItem(string Code, string Name, PlanCatalogPrice Price, PlanCatalogLimits Limits);
