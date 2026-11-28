namespace wa.application.UseCases.Collections;

/// <summary>HTTP body of <c>POST /api/v1/collections</c> (F-COL-001).</summary>
/// <param name="Title">Collection title; required after normalization.</param>
/// <param name="Description">Optional description.</param>
public sealed record CreateCollectionRequest(string? Title, string? Description);
