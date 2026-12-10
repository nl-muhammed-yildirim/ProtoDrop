using MediatR;

namespace wa.application.UseCases.Billing;

/// <summary>US-066-01 (FR-066-1, D-33, TA-4.2 #34): the public plan catalogue — every plan in sort order with effective limits and prices. Anonymous; persists nothing.</summary>
public sealed record GetPlanCatalogQuery : IRequest<IReadOnlyList<PlanCatalogItem>>;
