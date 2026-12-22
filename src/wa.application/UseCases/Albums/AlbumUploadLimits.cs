using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>The limit rules shared by the contribution draft and finalize: owner plan sizes, owner storage quota, then the album cap (the plan error wins, US-034-03).</summary>
internal static class AlbumUploadLimits
{
    /// <summary>Checks the declared sizes before any blob moves. Exactly-at-limit passes.</summary>
    /// <param name="album">The album.</param>
    /// <param name="sizes">Declared size in bytes of every file.</param>
    /// <param name="ownerLimits">Resolves the owner's plan limits.</param>
    /// <param name="transfers">Source of the owner's storage meter.</param>
    /// <param name="store">Source of the album totals.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The owner's plan limits, resolved once, when the files fit.</returns>
    /// <exception cref="TransferSizeExceededException">The selection exceeds the owner's plan limits.</exception>
    /// <exception cref="StorageQuotaExceededException">The files would take the owner's storage past STORAGE_QUOTA.</exception>
    /// <exception cref="AlbumContributionException">The files would take the album past its cap.</exception>
    internal static async Task<LimitsRecord> EnsureFitsAsync(
        Album album,
        IReadOnlyList<long> sizes,
        IOwnerPlanLimits ownerLimits,
        ITransferStore transfers,
        IAlbumContributionStore store,
        CancellationToken ct)
    {
        var limits = await ownerLimits.ForOwnerAsync(album.OwnerAppUserId, ct);
        var violation = SubmissionSize.Violation(sizes, limits);
        if (violation is not null) throw violation;

        var incoming = sizes.Sum();
        var used = await transfers.GetActiveStorageBytesAsync(album.OwnerAppUserId, ct);
        if (used + incoming > limits.StorageQuota) throw new StorageQuotaExceededException(used, incoming, limits.StorageQuota);

        if (album.MaxSizeBytes is not { } cap) return limits;
        var totals = await store.GetTotalsAsync([album.Id], ct);
        if (totals.GetValueOrDefault(album.Id).SizeBytes + incoming > cap) throw AlbumContributionException.ForFull(cap);
        return limits;
    }
}
