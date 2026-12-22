using wa.domain;
using wa.domain.Correlation;

namespace wa.application.UseCases.Albums;

/// <summary>The album a request may add to, and the contributor link it came with (null for the owner).</summary>
/// <param name="Album">The album.</param>
/// <param name="Token">The contributor link row; null when the owner is signed in.</param>
internal sealed record AlbumAccess(Album Album, ContributorToken? Token);

/// <summary>Who may see or add to an album: shared by the contribute page state, the draft and the finalize (US-036-01).</summary>
internal static class AlbumContributionAccess
{
    /// <summary>Checks a contributor link: signature, row and album, then revocation and expiry. The album status is left to the caller.</summary>
    /// <param name="store">Persistence port.</param>
    /// <param name="tokens">Token reader.</param>
    /// <param name="album">The album named by the route; null when unknown.</param>
    /// <param name="token">Token text from the request; may be null.</param>
    /// <param name="nowUtc">Current UTC instant.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The album and link row.</returns>
    /// <exception cref="AlbumContributionException">NotFound or LinkUpdated.</exception>
    internal static async Task<AlbumAccess> ByTokenAsync(
        IAlbumContributionStore store, ContributorLinkTokens tokens, Album? album, string? token, DateTime nowUtc, CancellationToken ct)
    {
        if (album is null || tokens.Read(token) is not { } tokenId) throw AlbumContributionException.For(AlbumContributionReason.NotFound);

        var row = await store.FindTokenAsync(tokenId, ct);
        if (row is null || row.AlbumId != album.Id) throw AlbumContributionException.For(AlbumContributionReason.NotFound);
        if (row.RevokedAtUtc is not null || row.ExpiresAtUtc <= nowUtc) throw AlbumContributionException.For(AlbumContributionReason.LinkUpdated);
        return new AlbumAccess(album, row);
    }

    /// <summary>Access for draft and finalize: a link token wins over a session; the owner may add to a closed album, a contributor may not.</summary>
    /// <param name="store">Persistence port.</param>
    /// <param name="tokens">Token reader.</param>
    /// <param name="albumId">The album from the route.</param>
    /// <param name="token">Token text from the body; null when the owner uploads.</param>
    /// <param name="userId">The session user; null when anonymous.</param>
    /// <param name="nowUtc">Current UTC instant.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The album and, for a contributor, the link row.</returns>
    /// <exception cref="AlbumContributionException">Unauthenticated, NotFound, LinkUpdated or Closed.</exception>
    internal static async Task<AlbumAccess> ForUploadAsync(
        IAlbumContributionStore store, ContributorLinkTokens tokens, Guid albumId, string? token, Guid? userId, DateTime nowUtc, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token))
        {
            if (userId is not { } owner) throw AlbumContributionException.For(AlbumContributionReason.Unauthenticated);
            return new AlbumAccess(await OwnedAsync(store, albumId, owner, ct), null);
        }

        var access = await ByTokenAsync(store, tokens, await store.FindAlbumAsync(albumId, ct), token, nowUtc, ct);
        if (access.Album.Status == AlbumStatus.Closed) throw AlbumContributionException.For(AlbumContributionReason.Closed);
        return access;
    }

    /// <summary>Reads an album the user owns.</summary>
    /// <param name="store">Persistence port.</param>
    /// <param name="albumId">The album.</param>
    /// <param name="userId">The session user.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The album.</returns>
    /// <exception cref="AlbumContributionException">NotFound when the album is unknown or belongs to someone else.</exception>
    internal static async Task<Album> OwnedAsync(IAlbumContributionStore store, Guid albumId, Guid userId, CancellationToken ct)
    {
        var album = await store.FindAlbumAsync(albumId, ct);
        return album is not null && album.OwnerAppUserId == userId ? album : throw AlbumContributionException.For(AlbumContributionReason.NotFound);
    }
}

/// <summary>The correlation id of the album events.</summary>
internal static class AlbumCorrelation
{
    /// <summary>Derives the correlation Guid from the W3C trace-id; falls back to a fresh Guid outside a request (same as CreateAlbumHandler).</summary>
    /// <returns>The correlation id for the event envelope.</returns>
    internal static Guid Current()
    {
        var traceId = CorrelationContext.CurrentRequest?.TraceId;
        return traceId is { Length: 32 } && traceId.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ? new Guid(traceId) : Guid.NewGuid();
    }
}
