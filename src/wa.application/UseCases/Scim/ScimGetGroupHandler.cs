using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-02: reads one group of the organization; a group of another organization is not found.</summary>
/// <param name="store">Persistence port.</param>
public sealed class ScimGetGroupHandler(IScimGroupStore store) : IRequestHandler<ScimGetGroupQuery, ScimGroupResource>
{
    private readonly IScimGroupStore _store = store;

    /// <inheritdoc />
    /// <exception cref="ScimRequestException">The group does not exist in the organization (404 <c>noTarget</c>).</exception>
    public async Task<ScimGroupResource> Handle(ScimGetGroupQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await _store.GetAsync(request.OrgId, request.Id, request.WithMembers, cancellationToken) ?? throw ScimRequestException.NotFound();
    }
}
