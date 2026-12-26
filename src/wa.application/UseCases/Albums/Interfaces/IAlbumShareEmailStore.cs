namespace wa.application.UseCases.Albums;

/// <summary>US-035-01: reads what the album invite email needs about one album. Implemented in wa.infrastructure.Persistence.</summary>
public interface IAlbumShareEmailStore
{
    /// <summary>Loads the album with its owner.</summary>
    /// <param name="albumId">The album.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The context; null when the album or owner row is missing.</returns>
    Task<AlbumShareEmailContext?> GetAsync(Guid albumId, CancellationToken ct);
}

/// <summary>Everything the album invite email needs.</summary>
/// <param name="AlbumTitle">Album title (user input).</param>
/// <param name="LinkId">The album's public link ID.</param>
/// <param name="OwnerEmail">The owner's address; the suppression key and the unsubscribe token subject; PII (TA-9.4).</param>
/// <param name="OwnerDisplayName">The owner's display name; may be empty; PII (TA-9.4).</param>
/// <param name="OwnerAppUserId">The owner's user id; the key for the sender-branding read (US-035-03).</param>
public sealed record AlbumShareEmailContext(string AlbumTitle, string LinkId, string OwnerEmail, string OwnerDisplayName, Guid OwnerAppUserId);
