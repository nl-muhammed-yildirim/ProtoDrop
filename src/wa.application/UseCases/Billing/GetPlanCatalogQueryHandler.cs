using MediatR;
using wa.application.Limits;
using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Billing;

/// <summary>
/// Handles <see cref="GetPlanCatalogQuery"/> (FR-066-1, D-33, TA-4.2 #34): lists plan codes, then resolves each plan's row, and effective limits through the caches.
/// Prices are read only through <see cref="PlanPrice.Read"/>; no Stripe id and no user data is ever copied.
/// </summary>
/// <param name="catalog">Port that lists plan codes in catalogue order.</param>
/// <param name="plans">Cached plan row reader.</param>
/// <param name="limits">Limits Registry resolver.</param>
public sealed class GetPlanCatalogQueryHandler(IPlanCatalogStore catalog, PlansCache plans, ILimitsProvider limits)
    : IRequestHandler<GetPlanCatalogQuery, IReadOnlyList<PlanCatalogItem>>
{
    private readonly IPlanCatalogStore _catalog = catalog;
    private readonly PlansCache _plans = plans;
    private readonly ILimitsProvider _limits = limits;

    /// <inheritdoc />
    public async Task<IReadOnlyList<PlanCatalogItem>> Handle(GetPlanCatalogQuery request, CancellationToken cancellationToken)
    {
        var codes = await _catalog.ListCodesAsync(cancellationToken);
        var items = new List<PlanCatalogItem>(codes.Count);
        foreach (var code in codes) // sequential: one DB round-trip at a time (GetPlanUsageHandler precedent)
        {
            var plan = await _plans.GetAsync(code, cancellationToken);
            var l = await _limits.Resolve(code, cancellationToken);
            items.Add(new PlanCatalogItem(plan.Code, plan.Name, PriceOf(plan),
                new PlanCatalogLimits(l.MaxTransferSize, l.MaxSingleFile, l.StorageQuota, l.RetentionDays,
                    l.IsMaxDownloadsInfinite() ? null : l.MaxDownloads, l.MaxEmails,
                    l.IsActiveTransfersMaxInfinite() ? null : l.ActiveTransfersMax)));
        }

        return items;
    }

    private static PlanCatalogPrice PriceOf(Plan plan)
    {
        PlanPrice price;
        try { price = PlanPrice.Read(plan); }                                       // AC-066-1.2: the only price parser
        catch (InvalidOperationException) { return PlanCatalogPrice.None; }          // JSON null = no price data (EC-066-1.1)
        return new PlanCatalogPrice(price.Currency, price.Monthly.Amount, price.Annual.Amount, price.PerSeatMonthly,
            price.PerSeatMonthly is null ? PlanCatalogPrice.PerPlan : PlanCatalogPrice.PerSeat); // EC-066-1.2
    }
}
