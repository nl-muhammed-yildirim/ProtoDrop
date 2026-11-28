namespace wa.application.UseCases.Collections;

/// <summary>HTTP body of <c>POST /api/v1/collections</c> (F-COL-001).</summary>
/// <param name="Title">Collection title; required after normalization.</param>
/// <param name="Description">Optional description.</param>
/// <param name="RequireName">Contributors must give a name; null applies the FR-025-1 default.</param>
/// <param name="RequireEmail">Contributors must give an email; null applies the FR-025-1 default.</param>
/// <param name="RequireFiles">Contributors must add files; null applies the FR-025-1 default.</param>
/// <param name="DueAt">Optional ISO-8601 due instant (D-24: end of the picked day in the collector's zone); null means no due date.</param>
public sealed record CreateCollectionRequest(string? Title, string? Description, bool? RequireName, bool? RequireEmail, bool? RequireFiles, string? DueAt);
