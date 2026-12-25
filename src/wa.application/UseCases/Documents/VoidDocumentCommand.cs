using MediatR;

namespace wa.application.UseCases.Documents;

/// <summary>Voids a document in flight for its owner (US-030-04, FR-030-7).</summary>
/// <param name="UserId">The signed-in owner.</param>
/// <param name="Id">The document id from the route (32-hex or dashed).</param>
public sealed record VoidDocumentCommand(Guid UserId, string? Id) : IRequest<VoidDocumentResult?>;

/// <summary>The outcome of a void.</summary>
/// <param name="Id">The document id.</param>
/// <param name="LinkId">The public link ID.</param>
/// <param name="Created">True when this call voided the document; false when it was already voided.</param>
public sealed record VoidDocumentResult(Guid Id, string LinkId, bool Created);
