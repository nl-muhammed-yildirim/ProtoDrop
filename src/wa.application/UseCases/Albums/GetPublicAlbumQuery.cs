using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>Anonymous read of an album by its public link (US-034-01).</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
/// <param name="UnlockToken">The album unlock token (US-034-02), if the caller holds one.</param>
/// <param name="IsMobile">True when the client sent ?m=1 (phone viewport, US-037-01); telemetry only.</param>
public sealed record GetPublicAlbumQuery(string LinkId, string? UnlockToken = null, bool IsMobile = false) : IRequest<GetPublicAlbumResult?>;
