using MediatR;

namespace wa.application.UseCases.Collections;

/// <summary>US-027-03: the owner changes one submission's status.</summary>
/// <param name="OwnerId">The signed-in owner.</param>
/// <param name="CollectionId">The collection the entry belongs to.</param>
/// <param name="EntryId">The entry to change.</param>
/// <param name="Status">The requested status wire name.</param>
public sealed record SetEntryStatusCommand(Guid OwnerId, Guid CollectionId, Guid EntryId, string? Status) : IRequest<SetEntryStatusResult?>;
