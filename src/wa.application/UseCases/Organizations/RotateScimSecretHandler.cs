using MediatR;
using Microsoft.Extensions.Configuration;
using wa.application.Telemetry;
using wa.application.UseCases.Sso;
using wa.domain.Scim;

namespace wa.application.UseCases.Organizations;

/// <summary>US-039-03 (FR-039-2, AC-039-3): generates or rotates the SCIM secret; the old secret keeps working for 24 hours. OrgAdmin only.</summary>
/// <param name="members">Reads the caller's role.</param>
/// <param name="store">Persistence port for the secret hashes.</param>
/// <param name="telemetry">Hashes the client IP for the audit row.</param>
/// <param name="configuration">Source of <c>Wa:Url:Api</c>.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class RotateScimSecretHandler(IOrgMemberStore members, IScimSecretStore store, WaTelemetryReporter telemetry, IConfiguration configuration, TimeProvider timeProvider)
    : IRequestHandler<RotateScimSecretCommand, RotateScimSecretResult>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IScimSecretStore _store = store;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly IConfiguration _configuration = configuration;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member, or the organization is gone.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    public async Task<RotateScimSecretResult> Handle(RotateScimSecretCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var secret = ScimSecret.Generate();
        var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
        await _store.RotateAsync(request.OrgId, ScimSecret.Hash(secret), now + ScimSecret.RotationGrace, request.UserId, ipHash, cancellationToken);
        var state = await _store.GetAsync(request.OrgId, cancellationToken) ?? throw new OrgNotFoundException();
        return new RotateScimSecretResult(secret, ScimStatusFactory.From(state, $"{SsoConfigUrls.Api(_configuration)}/scim/{state.Slug}", now));
    }
}
