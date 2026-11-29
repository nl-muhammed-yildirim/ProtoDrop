namespace wa.application.UseCases.Collections;

/// <summary>The entry's status after a <see cref="SetEntryStatusCommand"/>.</summary>
/// <param name="EntryId">The entry.</param>
/// <param name="Status">The current <c>CollectionEntryStatus</c> byte.</param>
public sealed record SetEntryStatusResult(Guid EntryId, byte Status);
