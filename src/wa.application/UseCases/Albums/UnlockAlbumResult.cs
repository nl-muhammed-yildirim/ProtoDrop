namespace wa.application.UseCases.Albums;

/// <summary>Result of <see cref="UnlockAlbumCommand"/>.</summary>
/// <param name="State">What happened.</param>
/// <param name="Token">The signed unlock token; set only when <paramref name="State"/> is <see cref="AlbumUnlockState.Unlocked"/>.</param>
public sealed record UnlockAlbumResult(AlbumUnlockState State, string? Token = null);
