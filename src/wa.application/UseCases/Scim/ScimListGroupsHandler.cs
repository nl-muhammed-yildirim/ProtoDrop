using MediatR;
using wa.domain.Scim;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-02 (FR-039-7, D3): lists the organization's groups with paging.</summary>
/// <param name="store">Persistence port.</param>
public sealed class ScimListGroupsHandler(IScimGroupStore store) : IRequestHandler<ScimListGroupsQuery, ScimGroupPage>
{
    private readonly IScimGroupStore _store = store;

    /// <inheritdoc />
    public Task<ScimGroupPage> Handle(ScimListGroupsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var start = Math.Max(1, request.StartIndex);
        var count = Math.Clamp(request.Count, 0, ScimProtocol.MaxCount);
        return _store.ListAsync(request.OrgId, request.Filter, start, count, request.WithMembers, cancellationToken);
    }
}
