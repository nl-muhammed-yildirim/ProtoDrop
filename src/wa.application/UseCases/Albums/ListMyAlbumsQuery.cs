using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>The signed-in owner's albums, newest first, cursor-paged (US-034-01, TA-4.2 #40).</summary>
/// <param name="OwnerId">The session user.</param>
/// <param name="After">Opaque cursor from the previous page (TA-4.1.4); null or empty for the first page.</param>
/// <param name="Limit">Page size, 1 to 25.</param>
public sealed record ListMyAlbumsQuery(Guid OwnerId, string? After, int Limit) : IRequest<ListMyAlbumsResult>;
