using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>The collection behind a public link, with the owner's name as a contributor may see it.</summary>
/// <param name="Collection">The collection behind the public link.</param>
/// <param name="CollectorName">The owner's public name (PII: never log it); null when <see cref="wa.domain.Collections.PublicCollectorName"/> withholds it.</param>
public sealed record SubmissionTarget(Collection Collection, string? CollectorName);
