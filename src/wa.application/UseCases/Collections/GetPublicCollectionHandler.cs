using MediatR;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Collections;

/// <summary>
/// Anonymous read of a collection by link (TA-4.2 #27). A malformed link answers null without a store call; an unknown link
/// answers null too, so the endpoint's 404 carries no enumeration signal. The result carries the owner's plan size limits (FR-026-4)
/// so the contributor's client can check a selection before uploading.
/// </summary>
/// <param name="store">Persistence port that reads the collection with its owner's public name.</param>
/// <param name="ownerLimits">Resolves the collection owner's plan limits.</param>
public sealed class GetPublicCollectionHandler(ISubmissionStore store, IOwnerPlanLimits ownerLimits) : IRequestHandler<GetPublicCollectionQuery, GetPublicCollectionResult?>
{
    private readonly ISubmissionStore _store = store;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;

    /// <inheritdoc />
    public async Task<GetPublicCollectionResult?> Handle(GetPublicCollectionQuery request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;

        var target = await _store.FindTargetAsync(request.LinkId, cancellationToken);
        if (target is null) return null;

        var collection = target.Collection;
        var limits = await _ownerLimits.ForOwnerAsync(collection.OwnerAppUserId, cancellationToken);
        var full = await _store.CountEntriesAsync(collection.Id, cancellationToken) >= Collection.MaxEntries;
        return new GetPublicCollectionResult(
            collection.Title, collection.Description, collection.RequireName, collection.RequireEmail, collection.RequireFiles,
            collection.Status, collection.DueAtUtc, limits.MaxTransferSize, limits.MaxSingleFile, target.CollectorName, full);
    }
}
