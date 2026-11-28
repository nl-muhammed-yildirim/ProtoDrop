using MediatR;

namespace wa.application.UseCases.Collections;

/// <summary>Creates a collection for the signed-in owner (US-025-01, endpoint 25).</summary>
/// <param name="OwnerAppUserId">The session user who owns the new collection.</param>
/// <param name="Title">Raw title from the request body.</param>
/// <param name="Description">Raw description from the request body.</param>
/// <param name="RequireName">Name toggle from the request body; null applies the default.</param>
/// <param name="RequireEmail">Email toggle from the request body; null applies the default.</param>
/// <param name="RequireFiles">Files toggle from the request body; null applies the default.</param>
/// <param name="DueAt">Raw ISO-8601 due instant from the request body; null means no due date.</param>
public sealed record CreateCollectionCommand(Guid OwnerAppUserId, string? Title, string? Description, bool? RequireName, bool? RequireEmail, bool? RequireFiles, string? DueAt = null) : IRequest<CreateCollectionResult>;
