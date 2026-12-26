using MediatR;
using wa.application.Limits;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-030-01 (AC-030-3, FR-030-6): the sender's tracking view. The plan gate applies first (D-40). A malformed, unknown or foreign link ID
/// answers null (404 NOT_FOUND) so the endpoint never reveals that a document exists.
/// </summary>
/// <param name="store">Persistence port.</param>
/// <param name="audit">Audit trail port.</param>
/// <param name="plan">Plan context of the current request.</param>
public sealed class GetDocumentTrackingHandler(IDocumentStore store, IDocumentAuditStore audit, IPlanContextAccessor plan) : IRequestHandler<GetDocumentTrackingQuery, DocumentTrackingResult?>
{
    private readonly IDocumentStore _store = store;
    private readonly IDocumentAuditStore _audit = audit;
    private readonly IPlanContextAccessor _plan = plan;

    /// <inheritdoc />
    /// <exception cref="DocumentForbiddenException">The plan does not include signing.</exception>
    public async Task<DocumentTrackingResult?> Handle(GetDocumentTrackingQuery request, CancellationToken cancellationToken)
    {
        var planContext = await _plan.GetAsync(cancellationToken);
        if (!planContext.Features.Sign)
            throw new DocumentForbiddenException();

        if (!LinkId.IsWellFormed(request.LinkId)) return null;

        var found = await _store.FindByLinkIdAsync(request.LinkId!, cancellationToken);
        if (found is null || found.Document.OwnerAppUserId != request.UserId) return null;

        var methods = await _store.ListSignMethodsAsync(found.Document.Id, cancellationToken);
        var turns = DocumentSigningChain.Turns(found.Recipients);
        var signers = found.Recipients
            .OrderBy(r => r.Order)
            .Select(r => new DocumentTrackingSigner(r.Order, r.Address, r.Status, r.SignedAtUtc, turns[r.Id], r.DeclineReason,
                r.Status == DocumentRecipientStatus.Signed && methods.TryGetValue(r.Id, out var m) ? SignMethod.WireName(m) : null))
            .ToList();
        var activity = (await _audit.ListByDocumentAsync(found.Document.Id, cancellationToken))
            .OrderBy(e => e.AtUtc).ThenBy(e => e.Id)
            .Select(e => new DocumentTrackingActivity(e.Type, e.ActorEmail, e.AtUtc))
            .ToList();
        return new DocumentTrackingResult(found.Document.Id, found.Document.LinkId, found.Document.Title, found.Document.Status, found.Document.CreatedAtUtc, signers, activity);
    }
}
