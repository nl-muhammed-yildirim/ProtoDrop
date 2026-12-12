namespace wa.application.UseCases.Collections;

/// <summary>The collection's state after a <see cref="ReopenCollectionCommand"/>.</summary>
/// <param name="CollectionId">The collection.</param>
/// <param name="Status">The current <c>CollectionStatus</c> byte (Open).</param>
/// <param name="DueAtUtc">The stored due instant (UTC); null when none is set.</param>
public sealed record ReopenCollectionResult(Guid CollectionId, byte Status, DateTime? DueAtUtc);
