using MediatR;

namespace wa.application.UseCases.Collections;

/// <summary>US-028-03 (FR-028-4): the owner re-opens a closed or past-due collection.</summary>
/// <param name="OwnerId">The signed-in owner.</param>
/// <param name="CollectionId">The collection to re-open.</param>
/// <param name="DueAt">Optional new due date as an ISO-8601 instant; null clears the old one.</param>
public sealed record ReopenCollectionCommand(Guid OwnerId, Guid CollectionId, string? DueAt) : IRequest<ReopenCollectionResult?>;
