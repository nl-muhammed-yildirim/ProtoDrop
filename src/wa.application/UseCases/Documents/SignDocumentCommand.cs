using MediatR;

namespace wa.application.UseCases.Documents;

/// <summary>Signs a document for one signer (US-031-01, FR-031-1..3). The token is the permission.</summary>
/// <param name="LinkId">The document link ID from the route.</param>
/// <param name="Token">The signer link token from the route.</param>
/// <param name="Method">Wire name of the method: draw, type or upload.</param>
/// <param name="Content">The raw image bytes; the handler bounds the read.</param>
/// <param name="ClientIp">Raw client IP for the audit entry; stored only as an HMAC (TA-9.4).</param>
/// <param name="UserAgent">Raw User-Agent for the audit entry; stored only as a browser family.</param>
public sealed record SignDocumentCommand(string? LinkId, string? Token, string? Method, Stream Content, string? ClientIp, string? UserAgent) : IRequest<SignDocumentResult?>;

/// <summary>The outcome of a sign.</summary>
/// <param name="LinkId">The public link ID.</param>
/// <param name="Title">The document title.</param>
/// <param name="SignedAtUtc">UTC instant this signer signed.</param>
/// <param name="Created">True when this call stored the signature; false when the signer had already signed (EC-031-1).</param>
public sealed record SignDocumentResult(string LinkId, string Title, DateTime SignedAtUtc, bool Created);
