namespace wa.application.UseCases.Collections;

/// <summary>US-028-03: how many collections one run of the f-expire collection-due step moved.</summary>
/// <param name="PastDue">Collections flipped Open → PastDue (FR-028-1).</param>
/// <param name="Closed">Collections flipped PastDue → Closed at the grace end (FR-028-3).</param>
public sealed record CollectionDueCounts(int PastDue, int Closed);
