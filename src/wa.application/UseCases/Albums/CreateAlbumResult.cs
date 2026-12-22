namespace wa.application.UseCases.Albums;

/// <summary>The created album as returned to the owner. It carries no expiry: albums do not expire (FR-034).</summary>
/// <param name="AlbumId">Primary key of the new album.</param>
/// <param name="LinkId">The minted 8-char public link ID.</param>
/// <param name="Title">The stored (normalized) title.</param>
/// <param name="Status">The status byte; see <see cref="wa.domain.AlbumStatus"/>.</param>
/// <param name="MaxSizeBytes">The stored size cap; null means the plan storage quota.</param>
/// <param name="HasPassword">True when the album is password protected; the hash is never returned.</param>
/// <param name="CreatedAtUtc">UTC creation instant.</param>
public sealed record CreateAlbumResult(Guid AlbumId, string LinkId, string Title, byte Status, long? MaxSizeBytes, bool HasPassword, DateTime CreatedAtUtc);
