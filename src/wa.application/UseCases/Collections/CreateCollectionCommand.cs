using MediatR;

namespace wa.application.UseCases.Collections;

/// <summary>Creates a collection for the signed-in owner (US-025-01, endpoint 25).</summary>
/// <param name="OwnerAppUserId">The session user who owns the new collection.</param>
/// <param name="Title">Raw title from the request body.</param>
/// <param name="Description">Raw description from the request body.</param>
public sealed record CreateCollectionCommand(Guid OwnerAppUserId, string? Title, string? Description) : IRequest<CreateCollectionResult>;
