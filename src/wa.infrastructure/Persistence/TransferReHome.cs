using Microsoft.EntityFrameworkCore;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// The one place that makes a user's transfers anonymous. Used by account deletion (T-008-06, no organization scope) and by removing an
/// organization member (US-040-02, organization scope). Runs inside the caller's transaction.
/// </summary>
internal static class TransferReHome
{
    /// <summary>
    /// Sets <see cref="Transfer.OwnerAppUserId"/> to null for the user's transfers. Status IN (0,1,3) - drafts, active and download-limit rows go anonymous;
    /// expired (2) rows die via the f-delete-transfers job anyway. <see cref="Transfer.SenderName"/> is a snapshot column and is never touched (FR-002-4).
    /// </summary>
    /// <param name="db">The context of the caller's transaction.</param>
    /// <param name="userId">The user whose transfers go anonymous.</param>
    /// <param name="orgId">Null re-homes every personal transfer (account deletion). A value limits the pass to that organization's transfers;
    /// a transfer has no organization attribution yet (F-ENT-006 / US-040-04 adds the filter here), so the result is 0 without a query.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The number of transfers made anonymous.</returns>
    internal static async Task<int> AnonymizeOwnedTransfersAsync(WaDbContext db, Guid userId, Guid? orgId, CancellationToken ct)
    {
        if (orgId is not null) return 0;

        return await db.Set<Transfer>()
            .Where(t => t.OwnerAppUserId == userId && t.Status != 2)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.OwnerAppUserId, (Guid?)null), ct);
    }
}
