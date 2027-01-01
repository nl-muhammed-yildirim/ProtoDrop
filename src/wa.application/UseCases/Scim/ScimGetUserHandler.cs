using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-01: reads one resource of the organization; a resource of another organization is not found.</summary>
/// <param name="store">Persistence port.</param>
public sealed class ScimGetUserHandler(IScimUserStore store) : IRequestHandler<ScimGetUserQuery, ScimUserResource>
{
    private readonly IScimUserStore _store = store;

    /// <inheritdoc />
    /// <exception cref="ScimRequestException">The resource does not exist in the organization (404 <c>noTarget</c>).</exception>
    public async Task<ScimUserResource> Handle(ScimGetUserQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await _store.GetAsync(request.OrgId, request.Id, cancellationToken) ?? throw ScimRequestException.NotFound();
    }
}
