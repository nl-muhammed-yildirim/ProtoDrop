using MediatR;
using wa.domain.Transfers;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// T-009-01 (TA-4.1.4 pin): decodes the cursor (base64("{createdAtUtc:O}:{id:N}")), asks the store for the next page,
/// and returns rows + NextCursor exactly as the store produced them (the store encodes it from the last row).
/// Malformed cursor → CursorFormatException propagates to the endpoint → 400 VALIDATION (existing closed-list member).
/// </summary>
/// <param name="transfers">Store that reads the owner's transfer list.</param>
public sealed class ListMyTransfersHandler(ITransferStore transfers) : IRequestHandler<ListMyTransfersQuery, ListMyTransfersResult>
{
    private readonly ITransferStore _transfers = transfers;

    /// <inheritdoc />
    public async Task<ListMyTransfersResult> Handle(ListMyTransfersQuery request, CancellationToken cancellationToken)
    {
        DateTime? afterUtc = null;
        Guid? afterIdExcluded = null;
        if (!string.IsNullOrEmpty(request.Cursor))
        {
            (afterUtc, afterIdExcluded) = CursorCodec.Decode(request.Cursor);
        }

        var (items, nextCursor) = await _transfers.ListByOwnerScopedAsync(request.OwnerId, afterUtc, afterIdExcluded, request.Limit, request.Statuses, request.WorkspaceId, cancellationToken);
        return new ListMyTransfersResult(items, nextCursor);
    }
}
