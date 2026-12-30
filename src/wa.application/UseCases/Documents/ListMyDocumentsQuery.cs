using MediatR;

namespace wa.application.UseCases.Documents;

/// <summary>Lists the session user's documents, newest first, cursor-paged (T-030-01-02, TA-4.1.4).</summary>
/// <param name="OwnerId">The session user.</param>
/// <param name="After">Cursor from the previous page; null or empty for the first page.</param>
/// <param name="Limit">Page size.</param>
public sealed record ListMyDocumentsQuery(Guid OwnerId, string? After, int Limit) : IRequest<ListMyDocumentsResult>;
