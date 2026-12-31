using MediatR;
using wa.application.Telemetry;
using wa.domain.Scim;

namespace wa.application.UseCases.Organizations;

/// <summary>
/// US-039-03 (FR-039-2, EC-039-3): accepts the current secret, or the previous one until its expiry. Every other case gives null and one
/// <c>scim_sync_failed</c> line. Known and unknown slugs take the same path to the failure: one slug lookup and a hash comparison, then no
/// awaited I/O, so the response does not wait on anything that depends on the slug existing. The "last rejected" time is only queued.
/// </summary>
/// <param name="store">Persistence port for the secret hashes.</param>
/// <param name="telemetry">Emits <c>scim_sync_failed</c>.</param>
/// <param name="timeProvider">Clock.</param>
/// <param name="rejections">Records the rejected time off the response path.</param>
public sealed class AuthenticateScimHandler(IScimSecretStore store, WaTelemetryReporter telemetry, TimeProvider timeProvider, IScimRejectionRecorder rejections)
    : IRequestHandler<AuthenticateScimCommand, Guid?>
{
    private const string BearerPrefix = "Bearer ";
    private const string UnknownSlug = "unknown";
    private const string Unauthorized = "unauthorized";

    private readonly IScimSecretStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _timeProvider = timeProvider;
    private readonly IScimRejectionRecorder _rejections = rejections;

    /// <inheritdoc />
    public async Task<Guid?> Handle(AuthenticateScimCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var header = request.Authorization;
        var token = header is not null && header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase) ? header[BearerPrefix.Length..].Trim() : null;
        var wellFormed = ScimSecret.IsWellFormed(token);
        var presented = ScimSecret.Hash(wellFormed ? token! : string.Empty);
        var state = await _store.FindBySlugAsync(request.OrgSlug, cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var current = ScimSecret.Matches(presented, state?.CurrentHash);
        var previous = ScimSecret.Matches(presented, state?.PreviousHash) && state?.PreviousExpiresAtUtc > now;
        if (state is not null && wellFormed && (current || previous)) return state.OrgId;

        _telemetry.ScimSyncFailed(state?.Slug ?? UnknownSlug, Unauthorized);
        if (state is not null) _rejections.Record(state.OrgId);
        return null;
    }
}
