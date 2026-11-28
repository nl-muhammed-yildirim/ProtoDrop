using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>The collection a contributor submits to, with the owner's display name for the confirmation.</summary>
/// <param name="Collection">The collection behind the public link.</param>
/// <param name="OwnerDisplayName">Display name of the collection owner (PII; only returned to the contributor who just submitted).</param>
public sealed record SubmissionTarget(Collection Collection, string OwnerDisplayName);
