using MediatR;

namespace wa.application.UseCases.Documents;

/// <summary>Declines a document for one signer (US-031-03, FR-031-6). The token is the permission.</summary>
/// <param name="LinkId">The document link ID from the route.</param>
/// <param name="Token">The signer link token from the route.</param>
/// <param name="Reason">Optional free-text reason; blank counts as none.</param>
/// <param name="ClientIp">Raw client IP for the audit entry; stored only as an HMAC (TA-9.4).</param>
/// <param name="UserAgent">Raw User-Agent for the audit entry; stored only as a browser family.</param>
public sealed record DeclineDocumentCommand(string? LinkId, string? Token, string? Reason, string? ClientIp, string? UserAgent) : IRequest<DeclineDocumentResult?>;

/// <summary>The outcome of a decline.</summary>
/// <param name="LinkId">The public link ID.</param>
/// <param name="Title">The document title.</param>
/// <param name="Created">True when this call stored the decline; false when the signer had already declined.</param>
public sealed record DeclineDocumentResult(string LinkId, string Title, bool Created);
