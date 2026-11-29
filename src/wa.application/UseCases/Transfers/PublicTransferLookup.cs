using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// The single link id → transfer rule of the public routes (TA-4.2#4–7): a link resolves once its transfer has been sent.
/// Every other case (draft, deleted, unknown or malformed link, unlisted status) is one indistinguishable NotFound (FR-003-9).
/// </summary>
public static class PublicTransferLookup
{
    /// <summary>Resolves a link id to its public state.</summary>
    /// <param name="store">Store that reads the transfer.</param>
    /// <param name="linkId">Link id from the route.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The state with the transfer and its files, or NotFound with neither.</returns>
    public static async Task<PublicTransferLookupResult> ResolveAsync(IPublicTransferStore store, string linkId, CancellationToken ct)
    {
        var (transfer, files) = await store.GetByLinkIdAsync(linkId, ct);
        var state = transfer is null || !LinkId.IsWellFormed(linkId)
            ? PublicTransferState.NotFound
            : transfer.Status switch
            {
                TransferStatus.Active or TransferStatus.Scheduled => PublicTransferState.Active,
                TransferStatus.Expired => PublicTransferState.Expired,
                TransferStatus.DownloadLimit => PublicTransferState.DownloadLimit,
                _ => PublicTransferState.NotFound
            };
        return state == PublicTransferState.NotFound
            ? new PublicTransferLookupResult(state, null, [])
            : new PublicTransferLookupResult(state, transfer, files);
    }
}
