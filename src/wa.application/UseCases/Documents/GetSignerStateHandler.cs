using MediatR;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-031-04 (FR-031-4, AC-031-3, EC-031-1, EC-031-5): resolves the screen a signer sees. Validity comes from state only (D-40):
/// the stateless token names the signer row, and the row status says whether the link is still usable. A bad token, an unknown link,
/// a foreign signer and a draft all answer null (404 NOT_FOUND) so the route is no oracle.
/// </summary>
/// <param name="store">Document persistence port.</param>
/// <param name="emailStore">Owner-name port for the voided screen.</param>
/// <param name="tokens">Signer link token reader.</param>
/// <param name="audit">Records the Viewed audit entry (T-032-01 contract).</param>
/// <param name="telemetry">Telemetry exit.</param>
/// <param name="sourceMinter">Mints the active signer's read link to the source PDF (T-031-01-02).</param>
public sealed class GetSignerStateHandler(IDocumentStore store, IDocumentSignerEmailStore emailStore, SignerLinkTokens tokens, DocumentAuditRecorder audit, WaTelemetryReporter telemetry, IDocumentSourceSasMinter sourceMinter)
    : IRequestHandler<GetSignerStateQuery, SignerStateResult?>
{
    private readonly IDocumentStore _store = store;
    private readonly IDocumentSignerEmailStore _emailStore = emailStore;
    private readonly SignerLinkTokens _tokens = tokens;
    private readonly DocumentAuditRecorder _audit = audit;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly IDocumentSourceSasMinter _sourceMinter = sourceMinter;

    /// <inheritdoc />
    public async Task<SignerStateResult?> Handle(GetSignerStateQuery request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        if (_tokens.Read(request.Token) is not { } recipientId) return null;

        var found = await _store.FindByLinkIdAsync(request.LinkId!, cancellationToken);
        if (found is null) return null;
        if (SignerPageStates.Resolve(found.Document.Status, found.Recipients, recipientId) is not { } state) return null;

        var recipient = found.Recipients.First(r => r.Id == recipientId);
        await _audit.RecordViewAsync(found.Document.Id, recipient, request.ClientIp, request.UserAgent, cancellationToken);
        _telemetry.SignStateViewed(state);

        string? waitingFor = null;
        string? senderName = null;
        DateTime? signedAt = null;
        Uri? documentUrl = null;
        switch (state)
        {
            case SignerPageState.Active:
                documentUrl = _sourceMinter.MintDocumentSource(found.Document.Id);
                break;
            case SignerPageState.Waiting:
                waitingFor = DocumentSigningChain.Current(found.Recipients)?.Address.Split('@')[0]; // FR-031-7: the name is the email local part
                break;
            case SignerPageState.Voided:
                var context = await _emailStore.GetAsync(found.Document.Id, cancellationToken);
                if (context is not null)
                {
                    senderName = context.OwnerDisplayName.Trim();
                    if (senderName.Length == 0) senderName = context.OwnerEmail.Split('@')[0];
                }

                break;
            case SignerPageState.Signed:
                signedAt = recipient.SignedAtUtc;
                break;
        }

        return new SignerStateResult(found.Document.Id, found.Document.LinkId, found.Document.Title, state, waitingFor, senderName, signedAt, documentUrl);
    }
}
