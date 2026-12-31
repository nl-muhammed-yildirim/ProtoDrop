using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>T-036-02-02: the owner asks for the read URL of one item of an album.</summary>
/// <param name="OwnerId">The session user.</param>
/// <param name="AlbumId">The album from the route.</param>
/// <param name="ItemId">The item id text from the route; may be malformed.</param>
/// <param name="Platform">The client's platform hint; set only for a Download tap.</param>
public sealed record GetMyAlbumItemUrlQuery(Guid OwnerId, Guid AlbumId, string ItemId, string? Platform = null) : IRequest<AlbumItemUrlResult?>;
