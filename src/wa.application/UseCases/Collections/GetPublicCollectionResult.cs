namespace wa.application.UseCases.Collections;

/// <summary>The public view of a collection: only what a contributor may see.</summary>
/// <param name="Title">The collection title.</param>
/// <param name="Description">The collection description; null when none.</param>
/// <param name="RequireName">Contributors must give a name.</param>
/// <param name="RequireEmail">Contributors must give an email.</param>
/// <param name="RequireFiles">Contributors must add files.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.CollectionStatus"/>.</param>
/// <param name="DueAtUtc">The due instant (UTC); null when none.</param>
/// <param name="MaxTransferSize">The owner plan's MAX_TRANSFER_SIZE in bytes: what one submission may total.</param>
/// <param name="MaxSingleFile">The owner plan's MAX_SINGLE_FILE in bytes.</param>
/// <param name="CollectorName">The owner's public name (D-34, US-068-03; PII: never log it); null when there is none to show.</param>
/// <param name="Full">True once the collection holds Collection.MaxEntries entries (D-37); the count itself is not exposed.</param>
public sealed record GetPublicCollectionResult(
    string Title, string? Description, bool RequireName, bool RequireEmail, bool RequireFiles, byte Status, DateTime? DueAtUtc,
    long MaxTransferSize, long MaxSingleFile, string? CollectorName, bool Full);
