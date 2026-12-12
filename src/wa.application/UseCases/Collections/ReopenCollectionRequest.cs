namespace wa.application.UseCases.Collections;

/// <summary>US-028-03 (FR-028-4): HTTP body of the re-open call.</summary>
/// <param name="DueAt">Optional new due date as an ISO-8601 instant; null or absent re-opens without a due date.</param>
public sealed record ReopenCollectionRequest(string? DueAt);
