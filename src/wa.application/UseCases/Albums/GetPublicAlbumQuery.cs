using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>Anonymous read of an album by its public link (US-034-01).</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
public sealed record GetPublicAlbumQuery(string LinkId) : IRequest<GetPublicAlbumResult?>;
