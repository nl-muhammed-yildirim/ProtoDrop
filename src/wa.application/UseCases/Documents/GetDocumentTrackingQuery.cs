using MediatR;
using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>Reads the sender's tracking view of one document (US-030-01, AC-030-3).</summary>
/// <param name="UserId">The session user.</param>
/// <param name="LinkId">The document link ID from the route.</param>
public sealed record GetDocumentTrackingQuery(Guid UserId, string? LinkId) : IRequest<DocumentTrackingResult?>;

/// <summary>The tracking view of one document.</summary>
/// <param name="Id">Primary key of the document.</param>
/// <param name="LinkId">The public link ID.</param>
/// <param name="Title">The document title.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.DocumentStatus"/>.</param>
/// <param name="CreatedAtUtc">UTC creation instant.</param>
/// <param name="Signers">The signers in signing order.</param>
public sealed record DocumentTrackingResult(Guid Id, string LinkId, string Title, byte Status, DateTime CreatedAtUtc, IReadOnlyList<DocumentTrackingSigner> Signers);

/// <summary>One signer in the tracking view.</summary>
/// <param name="Order">1-based signing order.</param>
/// <param name="Email">The signer's address; PII (TA-9.4).</param>
/// <param name="Status">The signer status byte; see <see cref="wa.domain.DocumentRecipientStatus"/>.</param>
/// <param name="SignedAtUtc">UTC instant the signer signed; null until then.</param>
/// <param name="Turn">Whose turn it is in the sequential chain (US-030-02).</param>
public sealed record DocumentTrackingSigner(int Order, string Email, byte Status, DateTime? SignedAtUtc, SignerTurn Turn);
