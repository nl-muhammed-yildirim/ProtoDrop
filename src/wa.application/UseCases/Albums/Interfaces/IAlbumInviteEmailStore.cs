namespace wa.application.UseCases.Albums;

/// <summary>US-036-01: reads what the contributor invite email needs about one link. Implemented in wa.infrastructure.Persistence.</summary>
public interface IAlbumInviteEmailStore
{
    /// <summary>Loads the link with its album and owner.</summary>
    /// <param name="tokenId">The contributor link row.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The context; null when the link, album or owner row is missing.</returns>
    Task<AlbumInviteEmailContext?> GetAsync(Guid tokenId, CancellationToken ct);
}

/// <summary>Everything the contributor invite email needs.</summary>
/// <param name="AlbumTitle">Album title (user input).</param>
/// <param name="LinkId">The album's public link ID.</param>
/// <param name="OwnerEmail">The owner's address; the suppression key and the unsubscribe token subject; PII (TA-9.4).</param>
/// <param name="Status">The album status byte; see <see cref="wa.domain.AlbumStatus"/>.</param>
/// <param name="ExpiresAtUtc">UTC expiry of the link; null means none.</param>
/// <param name="Revoked">True when the link was turned off.</param>
public sealed record AlbumInviteEmailContext(string AlbumTitle, string LinkId, string OwnerEmail, byte Status, DateTime? ExpiresAtUtc, bool Revoked);
