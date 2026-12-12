namespace wa.application.UseCases.Collections;

/// <summary>US-028-03: what the store saw when it re-opened a collection.</summary>
/// <param name="From">The <c>CollectionStatus</c> byte before the call.</param>
/// <param name="DueAtUtc">The stored due instant (UTC) after the call; null when none is set.</param>
public sealed record CollectionReopening(byte From, DateTime? DueAtUtc);
