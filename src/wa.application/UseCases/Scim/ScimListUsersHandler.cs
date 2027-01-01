using MediatR;
using wa.domain.Scim;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-01 (FR-039-7, D3): lists the organization's resources with paging.</summary>
/// <param name="store">Persistence port.</param>
public sealed class ScimListUsersHandler(IScimUserStore store) : IRequestHandler<ScimListUsersQuery, ScimUserPage>
{
    private readonly IScimUserStore _store = store;

    /// <inheritdoc />
    public Task<ScimUserPage> Handle(ScimListUsersQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var start = Math.Max(1, request.StartIndex);
        var count = Math.Clamp(request.Count, 0, ScimProtocol.MaxCount);
        return _store.ListAsync(request.OrgId, request.Filter, start, count, cancellationToken);
    }
}
