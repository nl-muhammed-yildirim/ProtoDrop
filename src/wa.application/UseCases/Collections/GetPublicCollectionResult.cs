namespace wa.application.UseCases.Collections;

/// <summary>The public view of a collection: only what a contributor may see.</summary>
/// <param name="Title">The collection title.</param>
/// <param name="Description">The collection description; null when none.</param>
/// <param name="RequireName">Contributors must give a name.</param>
/// <param name="RequireEmail">Contributors must give an email.</param>
/// <param name="RequireFiles">Contributors must add files.</param>
public sealed record GetPublicCollectionResult(string Title, string? Description, bool RequireName, bool RequireEmail, bool RequireFiles);
