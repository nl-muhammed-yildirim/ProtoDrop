using MediatR;
using wa.application.Blob;
using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-033-02 (AC-033-2, D-40): anonymous download of the final PDF through a personal link. The answer is null (404, one body for every cause, so the route
/// is no oracle) unless the document is Completed, the token was made for it, and the party is the owner or a signer who signed. Then the file check:
/// exists = a fresh 30-minute read URL; missing = the trigger is fired again and the caller polls.
/// </summary>
/// <param name="store">Reads the document and its signers by link id.</param>
/// <param name="tokens">Verifies the personal token.</param>
/// <param name="blobStore">Blob store used to check whether the final PDF exists.</param>
/// <param name="minter">Mints the 30-minute read URL.</param>
/// <param name="trigger">Fires final-PDF generation.</param>
public sealed class GetPartyFinalUrlHandler(
    IDocumentStore store,
    SignerLinkTokens tokens,
    IBlobStore blobStore,
    IDocumentFinalSasMinter minter,
    IDocumentFinalTrigger trigger) : IRequestHandler<GetPartyFinalUrlQuery, DocumentFinalUrlResult?>
{
    /// <summary>Seconds the client waits between polls (same as the owner route).</summary>
    private const int PollAfterSec = 2;

    private readonly IDocumentStore _store = store;
    private readonly SignerLinkTokens _tokens = tokens;
    private readonly IBlobStore _blobStore = blobStore;
    private readonly IDocumentFinalSasMinter _minter = minter;
    private readonly IDocumentFinalTrigger _trigger = trigger;

    /// <inheritdoc />
    public async Task<DocumentFinalUrlResult?> Handle(GetPartyFinalUrlQuery request, CancellationToken cancellationToken)
    {
        var found = await _store.FindByLinkIdAsync(request.LinkId, cancellationToken);
        if (found is null || found.Document.Status != DocumentStatus.Completed) return null;

        var doc = found.Document;
        if (_tokens.ReadFinal(request.Token, doc.Id) is not { } partyId) return null;
        if (partyId != doc.OwnerAppUserId && !found.Recipients.Any(r => r.Id == partyId && r.Status == DocumentRecipientStatus.Signed)) return null;

        bool exists;
        try
        {
            exists = await _blobStore.ExistsAsync(BlobPaths.DocumentFinal(doc.Id), cancellationToken);
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 503)
        {
            return new DocumentFinalUrlResult(DocumentFinalState.StorageUnavailable);
        }

        if (exists)
            return new DocumentFinalUrlResult(DocumentFinalState.Ok, Url: _minter.MintDocumentFinal(doc.Id));

        _trigger.Fire(doc.Id);
        return new DocumentFinalUrlResult(DocumentFinalState.Generating, PollAfterSec: PollAfterSec);
    }
}
