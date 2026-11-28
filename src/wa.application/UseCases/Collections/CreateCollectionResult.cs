namespace wa.application.UseCases.Collections;

/// <summary>The created collection as returned to the owner.</summary>
/// <param name="CollectionId">Primary key of the new collection.</param>
/// <param name="LinkId">The minted 8-char public link ID.</param>
/// <param name="Title">The stored (normalized) title.</param>
/// <param name="Description">The stored (normalized) description; null when none.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.CollectionStatus"/>.</param>
/// <param name="CreatedAtUtc">UTC creation instant.</param>
/// <param name="RequireName">The stored name toggle.</param>
/// <param name="RequireEmail">The stored email toggle.</param>
/// <param name="RequireFiles">The stored files toggle.</param>
/// <param name="DueAtUtc">The stored due instant (UTC); null when none.</param>
public sealed record CreateCollectionResult(Guid CollectionId, string LinkId, string Title, string? Description, byte Status, DateTime CreatedAtUtc, bool RequireName, bool RequireEmail, bool RequireFiles, DateTime? DueAtUtc);
