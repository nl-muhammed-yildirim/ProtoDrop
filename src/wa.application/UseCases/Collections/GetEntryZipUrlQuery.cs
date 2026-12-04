using MediatR;

namespace wa.application.UseCases.Collections;

/// <summary>US-027-02 (TA-4.2 #33): the owner's download of one entry's files as a single zip.</summary>
/// <param name="OwnerId">Id of the signed-in user; must own the collection.</param>
/// <param name="CollectionId">Collection the entry belongs to.</param>
/// <param name="EntryId">The entry to zip.</param>
public sealed record GetEntryZipUrlQuery(Guid OwnerId, Guid CollectionId, Guid EntryId) : IRequest<EntryZipResult>;
