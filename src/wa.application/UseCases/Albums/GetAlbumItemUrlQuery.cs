using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>Anonymous request for the read URL of one album item's original (US-036-03, AC-036-3).</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
/// <param name="ItemId">The item id text from the URL; may be malformed.</param>
/// <param name="UnlockToken">The album unlock token (US-034-02), if the caller holds one.</param>
/// <param name="Platform">Set by the Download tap (US-037-03): any value marks a download mint (album_download); null is a view mint (album_item_viewed).</param>
public sealed record GetAlbumItemUrlQuery(string LinkId, string ItemId, string? UnlockToken, string? Platform = null) : IRequest<AlbumItemUrlResult?>;

/// <summary>Outcome of an item URL request.</summary>
/// <param name="Gated">True when the album has a password and the token is missing or invalid; no URL is minted.</param>
/// <param name="Url">The 30-minute attachment read URL; null when gated.</param>
/// <param name="ExpiresAt">When the URL stops working; null when gated.</param>
public sealed record AlbumItemUrlResult(bool Gated, Uri? Url, DateTimeOffset? ExpiresAt);
