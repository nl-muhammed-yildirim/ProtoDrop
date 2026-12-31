using MediatR;
using Microsoft.Extensions.Configuration;
using wa.application.UseCases.Sso;

namespace wa.application.UseCases.Organizations;

/// <summary>US-038-01 (FR-038-1, TA-4.2 #73): lists the configured providers and the redirect URI to register at the IdP. OrgAdmin only.</summary>
/// <param name="members">Reads the caller's role.</param>
/// <param name="orgs">Reads the organization slug.</param>
/// <param name="store">Persistence port for the configuration.</param>
/// <param name="configuration">Source of <c>Wa:Url:Api</c>.</param>
/// <param name="scim">Reads the SCIM state (US-039-03).</param>
/// <param name="timeProvider">Clock.</param>
public sealed class GetIdpConfigsHandler(IOrgMemberStore members, IOrganizationStore orgs, IIdpConfigStore store, IConfiguration configuration, IScimSecretStore scim, TimeProvider timeProvider)
    : IRequestHandler<GetIdpConfigsQuery, IdpConfigList>
{
    private readonly IOrgMemberStore _members = members;
    private readonly IOrganizationStore _orgs = orgs;
    private readonly IIdpConfigStore _store = store;
    private readonly IConfiguration _configuration = configuration;
    private readonly IScimSecretStore _scim = scim;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    /// <exception cref="OrgNotFoundException">The caller is not an active member.</exception>
    /// <exception cref="OrganizationForbiddenException">The caller is not an OrgAdmin.</exception>
    public async Task<IdpConfigList> Handle(GetIdpConfigsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OrgAdminAccess.RequireAdminAsync(_members, request.OrgId, request.UserId, cancellationToken);
        var mine = await _orgs.ListForMemberAsync(request.UserId, cancellationToken);
        var org = mine.FirstOrDefault(o => o.Id == request.OrgId) ?? throw new OrgNotFoundException();
        var items = await _store.ListAsync(request.OrgId, cancellationToken);
        return new IdpConfigList(items, SsoUrls.CallbackUri(SsoConfigUrls.Api(_configuration), org.Slug))
        {
            UnlinkedMembers = await _store.CountUnlinkedMembersAsync(request.OrgId, true, cancellationToken),
            Scim = ScimStatusFactory.From(await _scim.GetAsync(request.OrgId, cancellationToken), $"{SsoConfigUrls.Api(_configuration)}/scim/{org.Slug}", _timeProvider.GetUtcNow().UtcDateTime),
        };
    }
}
