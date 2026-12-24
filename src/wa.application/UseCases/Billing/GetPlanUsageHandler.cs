using MediatR;
using wa.application.Limits;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Billing;

/// <summary>Handles <see cref="GetPlanUsageQuery"/>: combines the request's plan context with the user's live storage and active-transfer counts.</summary>
public sealed class GetPlanUsageHandler : IRequestHandler<GetPlanUsageQuery, PlanUsageResult>
{
    private readonly IPlanContextAccessor _planContext;
    private readonly ITransferStore _transfers;
    private readonly ICollectorNameStore _collectorNames;

    /// <summary>Initializes a new instance of the <see cref="GetPlanUsageHandler"/> class.</summary>
    /// <param name="planContext">Accessor for the request's plan, limits and features.</param>
    /// <param name="transfers">Store that counts the user's active transfers and bytes.</param>
    /// <param name="collectorNames">Store that resolves the public collector name for the create preview.</param>
    /// <exception cref="ArgumentNullException">Thrown when any argument is null.</exception>
    public GetPlanUsageHandler(IPlanContextAccessor planContext, ITransferStore transfers, ICollectorNameStore collectorNames)
    {
        _planContext = planContext ?? throw new ArgumentNullException(nameof(planContext));
        _transfers = transfers ?? throw new ArgumentNullException(nameof(transfers));
        _collectorNames = collectorNames ?? throw new ArgumentNullException(nameof(collectorNames));
    }

    /// <inheritdoc />
    public async Task<PlanUsageResult> Handle(GetPlanUsageQuery request, CancellationToken ct)
    {
        var plan = await _planContext.GetAsync(ct);   // FR-020-1: the only plan read

        // Sequential keeps one DB round-trip at a time per request.
        var usedBytes = await _transfers.GetActiveStorageBytesAsync(request.UserId, ct);
        var activeCount = await _transfers.GetActiveTransferCountAsync(request.UserId, ct);
        var collectorName = plan.Features.Collect ? await _collectorNames.FindPublicNameAsync(request.UserId, ct) : null; // US-068-01: only Collect plans see the preview

        return new PlanUsageResult(
            plan.PlanCode,
            usedBytes,
            plan.Limits.StorageQuota,
            activeCount,
            plan.Limits.IsActiveTransfersMaxInfinite() ? null : plan.Limits.ActiveTransfersMax,
            plan.Limits.MaxTransferSize,
            plan.Limits.MaxSingleFile,
            plan.Features.Scheduling,   // US-022-01 (FR-022-3): lets the SPA disable the schedule control on Free
            plan.Features.Analytics,   // US-023-01 (FR-023-5): lets the SPA skip the analytics call on Free
            plan.Features.Collect,    // US-025-01 (D-23): lets the SPA show the Collect gate before the user types
            RetentionDays: plan.Limits.RetentionDays,   // US-062-01: drop zone close date
            CollectorName: collectorName,   // US-068-01 (D-34)
            Albums: plan.Features.Albums,
            Sign: plan.Features.Sign);   // US-030-01 (D-40): lets the SPA show the Sign gate before the user types
    }
}
