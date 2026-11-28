using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>Resolves the limits of a collection owner's plan (FR-026-4): a guest submission is bound by the owner's plan, never the guest's.</summary>
public interface IOwnerPlanLimits
{
    /// <summary>Returns the effective limits of the plan the owner is on; a missing user row resolves to the guest plan.</summary>
    /// <param name="ownerAppUserId">Id of the collection owner.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The owner's effective limits.</returns>
    Task<LimitsRecord> ForOwnerAsync(Guid ownerAppUserId, CancellationToken ct);
}
