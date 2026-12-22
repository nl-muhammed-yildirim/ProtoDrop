using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>The owner invites someone to add to an album (US-036-01).</summary>
/// <param name="OwnerId">The session user.</param>
/// <param name="AlbumId">The album from the route.</param>
/// <param name="Email">Address as typed; null or blank is refused.</param>
public sealed record InviteAlbumContributorCommand(Guid OwnerId, Guid AlbumId, string? Email) : IRequest<InviteAlbumContributorResult>;

/// <summary>The issued link; the token itself is never returned to the owner.</summary>
/// <param name="Id">The link row id.</param>
/// <param name="ExpiresAtUtc">UTC instant the link stops working.</param>
public sealed record InviteAlbumContributorResult(Guid Id, DateTime ExpiresAtUtc);
