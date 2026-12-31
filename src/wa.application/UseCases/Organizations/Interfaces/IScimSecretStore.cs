namespace wa.application.UseCases.Organizations;

/// <summary>US-039-03: persistence port for the SCIM secret hashes of an organization. Every write that an admin makes also writes its <c>scim.secret_changed</c> audit row in the same transaction.</summary>
public interface IScimSecretStore
{
    /// <summary>Reads the SCIM state by organization id.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The state, or null when the organization does not exist.</returns>
    Task<ScimSecretState?> GetAsync(Guid orgId, CancellationToken ct);

    /// <summary>Reads the SCIM state by organization slug (the SCIM route key).</summary>
    /// <param name="orgSlug">The slug from the route.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The state, or null when no organization has this slug.</returns>
    Task<ScimSecretState?> FindBySlugAsync(string orgSlug, CancellationToken ct);

    /// <summary>Stores a new current secret hash; the old current becomes the previous one with the given expiry.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="newHash">SHA-256 of the new secret.</param>
    /// <param name="previousExpiresAtUtc">UTC instant the old secret stops working.</param>
    /// <param name="actorId">The admin.</param>
    /// <param name="ipHash">Keyed hash of the client IP, or null.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns><see cref="ScimSecretChange.Generated"/> for a first secret, else <see cref="ScimSecretChange.Rotated"/>.</returns>
    Task<ScimSecretChange> RotateAsync(Guid orgId, byte[] newHash, DateTime previousExpiresAtUtc, Guid actorId, string? ipHash, CancellationToken ct);

    /// <summary>Revokes the secrets.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="previousOnly">True to remove only the live previous secret; false to remove everything.</param>
    /// <param name="nowUtc">The current UTC instant; a previous secret that is past its expiry counts as gone.</param>
    /// <param name="actorId">The admin.</param>
    /// <param name="ipHash">Keyed hash of the client IP, or null.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>False when there was nothing to revoke.</returns>
    Task<bool> RevokeAsync(Guid orgId, bool previousOnly, DateTime nowUtc, Guid actorId, string? ipHash, CancellationToken ct);

    /// <summary>Records a successful sync (called by the SCIM sync routes).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the time is stored.</returns>
    Task MarkSyncedAsync(Guid orgId, DateTime nowUtc, CancellationToken ct);

    /// <summary>Records a request refused for its secret.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the time is stored.</returns>
    Task MarkRejectedAsync(Guid orgId, DateTime nowUtc, CancellationToken ct);

    /// <summary>Lists organizations with an active secret and a known last sync.</summary>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>One entry per organization.</returns>
    Task<IReadOnlyList<ScimSyncAge>> ListSyncAgesAsync(CancellationToken ct);
}
