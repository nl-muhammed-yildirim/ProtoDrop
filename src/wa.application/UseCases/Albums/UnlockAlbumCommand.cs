using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>Anonymous password unlock of an album (US-034-02).</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
/// <param name="Password">The submitted password; null when the body carried none.</param>
public sealed record UnlockAlbumCommand(string LinkId, string? Password) : IRequest<UnlockAlbumResult>;
