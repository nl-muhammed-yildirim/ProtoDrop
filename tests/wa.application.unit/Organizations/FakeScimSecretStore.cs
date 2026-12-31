using wa.application.UseCases.Organizations;

namespace wa.application.unit.Organizations;

/// <summary>In-memory <see cref="IScimSecretStore"/> with the same rotate and revoke rules as the SQL store (US-039-03).</summary>
internal sealed class FakeScimSecretStore(Guid orgId, string slug = "acme") : IScimSecretStore
{
    private byte[]? _current;
    private byte[]? _previous;
    private DateTime? _previousExpires;

    public DateTime? LastSync { get; set; }
    public DateTime? LastRejected { get; private set; }
    public int RejectedCount { get; private set; }
    public Func<Task>? OnMarkRejected { get; set; }
    public Guid? LastActor { get; private set; }
    public string? LastIpHash { get; private set; }
    public ScimSecretChange? LastChange { get; private set; }

    private ScimSecretState State => new(orgId, slug, _current, _previous, _previousExpires, LastSync, LastRejected);

    public Task<ScimSecretState?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult<ScimSecretState?>(id == orgId ? State : null);

    public Task<ScimSecretState?> FindBySlugAsync(string orgSlug, CancellationToken ct) => Task.FromResult<ScimSecretState?>(orgSlug == slug ? State : null);

    public Task<ScimSecretChange> RotateAsync(Guid id, byte[] newHash, DateTime previousExpiresAtUtc, Guid actorId, string? ipHash, CancellationToken ct)
    {
        var change = _current is null ? ScimSecretChange.Generated : ScimSecretChange.Rotated;
        _previous = _current;
        _previousExpires = _current is null ? null : previousExpiresAtUtc;
        _current = newHash;
        LastActor = actorId;
        LastIpHash = ipHash;
        LastChange = change;
        return Task.FromResult(change);
    }

    public Task<bool> RevokeAsync(Guid id, bool previousOnly, DateTime nowUtc, Guid actorId, string? ipHash, CancellationToken ct)
    {
        LastActor = actorId;
        LastIpHash = ipHash;
        if (previousOnly)
        {
            if (_previous is null || _previousExpires is not { } e || e <= nowUtc) return Task.FromResult(false);
            _previous = null;
            _previousExpires = null;
            LastChange = ScimSecretChange.PreviousRevoked;
            return Task.FromResult(true);
        }

        if (_current is null) return Task.FromResult(false);
        _current = null;
        _previous = null;
        _previousExpires = null;
        LastChange = ScimSecretChange.Revoked;
        return Task.FromResult(true);
    }

    public Task MarkSyncedAsync(Guid id, DateTime nowUtc, CancellationToken ct)
    {
        LastSync = nowUtc;
        return Task.CompletedTask;
    }

    public Task MarkRejectedAsync(Guid id, DateTime nowUtc, CancellationToken ct)
    {
        LastRejected = nowUtc;
        RejectedCount++;
        return OnMarkRejected?.Invoke() ?? Task.CompletedTask;
    }

    public Task<IReadOnlyList<ScimSyncAge>> ListSyncAgesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ScimSyncAge>>(_current is not null && LastSync is { } s ? [new ScimSyncAge(slug, s)] : []);
}
