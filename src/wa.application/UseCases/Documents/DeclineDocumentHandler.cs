using MediatR;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Analytics;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-031-03 (FR-031-6, AC-031-5): declines for one signer. Order: link and token gates (null = 404), state gate
/// (declined = idempotent success, other non-active = <see cref="SignStateChangedException"/>), reason validation, then one store
/// transaction. Publishes no event: the chain stops on Declined, so the document never completes.
/// </summary>
/// <param name="store">Document persistence port.</param>
/// <param name="tokens">Signer link token reader.</param>
/// <param name="telemetry">Telemetry exit and the keyed IP hash.</param>
/// <param name="time">Clock source.</param>
public sealed class DeclineDocumentHandler(
    IDocumentStore store,
    SignerLinkTokens tokens,
    WaTelemetryReporter telemetry,
    TimeProvider time) : IRequestHandler<DeclineDocumentCommand, DeclineDocumentResult?>
{
    private readonly IDocumentStore _store = store;
    private readonly SignerLinkTokens _tokens = tokens;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="SignStateChangedException">The signer's state is not active.</exception>
    /// <exception cref="DocumentValidationException">The reason is over the limit.</exception>
    public async Task<DeclineDocumentResult?> Handle(DeclineDocumentCommand request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        if (_tokens.Read(request.Token) is not { } recipientId) return null;

        var found = await _store.FindByLinkIdAsync(request.LinkId!, cancellationToken);
        if (found is null) return null;
        if (SignerPageStates.Resolve(found.Document.Status, found.Recipients, recipientId) is not { } state) return null;

        var document = found.Document;
        var recipient = found.Recipients.First(r => r.Id == recipientId);
        if (state == SignerPageState.Declined)
            return new DeclineDocumentResult(document.LinkId, document.Title, false);
        if (state != SignerPageState.Active)
            throw new SignStateChangedException();

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is not null && reason.Length > DocumentRecipient.DeclineReasonMaxLength)
            throw DocumentValidationException.ForField("reason", $"Keep the reason to {DocumentRecipient.DeclineReasonMaxLength} characters.");

        var now = _time.GetUtcNow().UtcDateTime;
        var audit = AuditEntry.Declined(
            document.Id,
            recipient.Id,
            recipient.Address,
            string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp),
            BrowserFamily.FromUserAgent(request.UserAgent),
            now);

        var outcome = await _store.TryDeclineAsync(new DeclineAttempt(document.Id, recipient.Id, reason, audit, now), cancellationToken);
        switch (outcome)
        {
            case DeclineOutcome.StateChanged:
                throw new SignStateChangedException();
            case DeclineOutcome.AlreadyDeclined:
                return new DeclineDocumentResult(document.LinkId, document.Title, false);
        }

        _telemetry.DocumentDeclined(document.Id);
        return new DeclineDocumentResult(document.LinkId, document.Title, true);
    }
}
