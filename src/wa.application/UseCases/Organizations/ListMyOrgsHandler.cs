using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-01 (TA-4.2 #51): lists the caller's active organizations, the primary organization first, then by name.</summary>
/// <param name="store">Persistence port for organizations.</param>
public sealed class ListMyOrgsHandler(IOrganizationStore store) : IRequestHandler<ListMyOrgsQuery, IReadOnlyList<MyOrgSummary>>
{
    private readonly IOrganizationStore _store = store;

    /// <inheritdoc />
    public async Task<IReadOnlyList<MyOrgSummary>> Handle(ListMyOrgsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await _store.ListForMemberAsync(request.UserId, cancellationToken);
    }
}
