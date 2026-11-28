namespace wa.application.UseCases.Collections;

/// <summary>The public view of a collection: only what a contributor may see.</summary>
/// <param name="Title">The collection title.</param>
/// <param name="Description">The collection description; null when none.</param>
public sealed record GetPublicCollectionResult(string Title, string? Description);
