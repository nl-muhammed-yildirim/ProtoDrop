using MediatR;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Collections;

/// <summary>
/// Anonymous read of a collection by link (TA-4.2 #27). A malformed link answers null without a store call; an unknown link
/// answers null too, so the endpoint's 404 carries no enumeration signal. The result carries the owner's plan size limits (FR-026-4)
/// so the contributor's client can check a selection before uploading.
/// </summary>
/// <param name="store">Persistence port for collections.</param>
/// <param name="ownerLimits">Resolves the collection owner's plan limits.</param>
public sealed class GetPublicCollectionHandler(ICollectionStore store, IOwnerPlanLimits ownerLimits) : IRequestHandler<GetPublicCollectionQuery, GetPublicCollectionResult?>
{
    private readonly ICollectionStore _store = store;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;

    /// <inheritdoc />
    public async Task<GetPublicCollectionResult?> Handle(GetPublicCollectionQuery request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;

        var collection = await _store.FindByLinkIdAsync(request.LinkId, cancellationToken);
        if (collection is null) return null;

        var limits = await _ownerLimits.ForOwnerAsync(collection.OwnerAppUserId, cancellationToken);
        return new GetPublicCollectionResult(
            collection.Title, collection.Description, collection.RequireName, collection.RequireEmail, collection.RequireFiles,
            collection.Status, collection.DueAtUtc, limits.MaxTransferSize, limits.MaxSingleFile);
    }
}
