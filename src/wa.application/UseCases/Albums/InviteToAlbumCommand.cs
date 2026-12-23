using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>The owner invites people to an album by email (US-035-01).</summary>
/// <param name="OwnerId">The session user.</param>
/// <param name="AlbumId">The album from the route.</param>
/// <param name="Emails">Items as typed; each may hold several addresses separated by commas, semicolons or whitespace.</param>
public sealed record InviteToAlbumCommand(Guid OwnerId, Guid AlbumId, IReadOnlyList<string?> Emails) : IRequest<InviteToAlbumResult>;

/// <summary>The accepted invite.</summary>
/// <param name="AlbumId">The album.</param>
/// <param name="Invited">Number of unique addresses accepted.</param>
public sealed record InviteToAlbumResult(Guid AlbumId, int Invited);
