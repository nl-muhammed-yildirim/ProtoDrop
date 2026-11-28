using MediatR;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Collections;

/// <summary>
/// Anonymous read of a collection by link (TA-4.2 #27). A malformed link answers null without a store call; an unknown link
/// answers null too, so the endpoint's 404 carries no enumeration signal.
/// </summary>
/// <param name="store">Persistence port for collections.</param>
public sealed class GetPublicCollectionHandler(ICollectionStore store) : IRequestHandler<GetPublicCollectionQuery, GetPublicCollectionResult?>
{
    private readonly ICollectionStore _store = store;

    /// <inheritdoc />
    public async Task<GetPublicCollectionResult?> Handle(GetPublicCollectionQuery request, CancellationToken cancellationToken)
    {
        if (!IsWellFormed(request.LinkId)) return null;

        var collection = await _store.FindByLinkIdAsync(request.LinkId, cancellationToken);
        return collection is null ? null : new GetPublicCollectionResult(
            collection.Title, collection.Description, collection.RequireName, collection.RequireEmail, collection.RequireFiles,
            collection.Status, collection.DueAtUtc);
    }

    /// <summary>True when the link is exactly <see cref="LinkId.Length"/> chars from <see cref="LinkId.Charset"/>.</summary>
    private static bool IsWellFormed(string? linkId)
    {
        if (linkId is null || linkId.Length != LinkId.Length) return false;
        foreach (var c in linkId)
            if (!LinkId.Charset.Contains(c, StringComparison.Ordinal)) return false;
        return true;
    }
}
