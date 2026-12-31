using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>T-036-02-02: the owner reads one page of an album's items without a password.</summary>
/// <param name="OwnerId">The session user.</param>
/// <param name="AlbumId">The album from the route.</param>
/// <param name="Cursor">Opaque cursor of the previous page; null for the first page.</param>
/// <param name="Limit">Page size, 1 to 25.</param>
public sealed record ListMyAlbumItemsQuery(Guid OwnerId, Guid AlbumId, string? Cursor, int Limit) : IRequest<ListAlbumItemsResult>;
