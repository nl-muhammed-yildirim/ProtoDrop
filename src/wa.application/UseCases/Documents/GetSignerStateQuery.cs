using MediatR;
using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>Reads what a signer sees at their link (US-031-04, FR-031-4). The token is the permission.</summary>
/// <param name="LinkId">The document link ID from the route.</param>
/// <param name="Token">The signer link token from the route.</param>
/// <param name="ClientIp">Raw client IP for the audit view; stored only as an HMAC (TA-9.4).</param>
/// <param name="UserAgent">Raw User-Agent for the audit view; stored only as a browser family.</param>
public sealed record GetSignerStateQuery(string? LinkId, string? Token, string? ClientIp, string? UserAgent) : IRequest<SignerStateResult?>;

/// <summary>The state screen of one signer.</summary>
/// <param name="DocumentId">Primary key of the document.</param>
/// <param name="LinkId">The public link ID.</param>
/// <param name="Title">The document title.</param>
/// <param name="State">The resolved page state.</param>
/// <param name="WaitingFor">Waiting only: local part of the address of the signer whose turn it is; PII (TA-9.4).</param>
/// <param name="SenderName">Voided only: the owner's display name, or the local part of their address.</param>
/// <param name="SignedAtUtc">Signed only: UTC instant this signer signed.</param>
/// <param name="DocumentUrl">Active only: 30-minute inline read SAS on the source PDF (D2); null in every other state. Never logged (TA-9.4).</param>
public sealed record SignerStateResult(Guid DocumentId, string LinkId, string Title, SignerPageState State, string? WaitingFor, string? SenderName, DateTime? SignedAtUtc, Uri? DocumentUrl);
