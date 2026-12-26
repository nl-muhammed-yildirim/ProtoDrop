using MediatR;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-033-01 (FR-033-1, AC-033-3, EC-033-4): owner-only download of the final PDF. Order: plan gate (403), id/owner/status gates
/// (null = 404, so a voided or foreign document is no oracle), then the file check: exists = a fresh 30-minute read URL (D-40);
/// missing = the trigger is fired again and the caller polls. A completed document that retention deleted answers Expired to its former owner only (EC-033-3).
/// </summary>
/// <param name="source">Reads the document's owner, status and signers.</param>
/// <param name="blobStore">Blob store used to check whether the final PDF exists.</param>
/// <param name="minter">Mints the 30-minute read URL.</param>
/// <param name="trigger">Fires final-PDF generation.</param>
/// <param name="plan">Plan context of the current request.</param>
/// <param name="expiry">Remembers documents deleted after retention.</param>
public sealed class GetDocumentFinalUrlHandler(
    IDocumentFinalSource source,
    IBlobStore blobStore,
    IDocumentFinalSasMinter minter,
    IDocumentFinalTrigger trigger,
    IPlanContextAccessor plan,
    IDocumentExpirySource expiry) : IRequestHandler<GetDocumentFinalUrlQuery, DocumentFinalUrlResult?>
{
    /// <summary>Seconds the client waits between polls (same as the zip).</summary>
    private const int PollAfterSec = 2;

    private readonly IDocumentFinalSource _source = source;
    private readonly IBlobStore _blobStore = blobStore;
    private readonly IDocumentFinalSasMinter _minter = minter;
    private readonly IDocumentFinalTrigger _trigger = trigger;
    private readonly IPlanContextAccessor _plan = plan;
    private readonly IDocumentExpirySource _expiry = expiry;

    /// <inheritdoc />
    /// <exception cref="DocumentForbiddenException">The plan does not include signing.</exception>
    public async Task<DocumentFinalUrlResult?> Handle(GetDocumentFinalUrlQuery request, CancellationToken cancellationToken)
    {
        var planContext = await _plan.GetAsync(cancellationToken);
        if (!planContext.Features.Sign)
            throw new DocumentForbiddenException();

        if (!Guid.TryParse(request.Id, out var id)) return null;
        var doc = await _source.GetAsync(id, cancellationToken);
        if (doc is null)
            return await _expiry.IsExpiredForOwnerAsync(id, request.UserId, cancellationToken) ? new DocumentFinalUrlResult(DocumentFinalState.Expired) : null;
        if (doc.OwnerAppUserId != request.UserId || doc.Status != DocumentStatus.Completed) return null;

        bool exists;
        try
        {
            exists = await _blobStore.ExistsAsync(BlobPaths.DocumentFinal(id), cancellationToken);
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 503)
        {
            return new DocumentFinalUrlResult(DocumentFinalState.StorageUnavailable);
        }

        if (exists)
            return new DocumentFinalUrlResult(DocumentFinalState.Ok, Url: _minter.MintDocumentFinal(id));

        _trigger.Fire(id);
        return new DocumentFinalUrlResult(DocumentFinalState.Generating, PollAfterSec: PollAfterSec);
    }
}
