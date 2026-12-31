using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>US-036-04: the owner closes or re-opens an album.</summary>
/// <param name="OwnerId">The session user.</param>
/// <param name="AlbumId">The album from the route.</param>
/// <param name="Status">The wire name from the body: <c>active</c> or <c>closed</c>; null keeps the status when a cover is given.</param>
/// <param name="CoverItemId">T-036-02-02: the item to show first, as GUID text; null leaves the cover as it is.</param>
public sealed record SetAlbumStatusCommand(Guid OwnerId, Guid AlbumId, string? Status, string? CoverItemId = null) : IRequest<SetAlbumStatusResult>;

/// <summary>The stored status after the change.</summary>
/// <param name="AlbumId">The album.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.AlbumStatus"/>.</param>
public sealed record SetAlbumStatusResult(Guid AlbumId, byte Status);
