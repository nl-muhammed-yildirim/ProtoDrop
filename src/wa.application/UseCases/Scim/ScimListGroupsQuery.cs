using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Lists SCIM groups (US-039-02, FR-039-7).</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="Filter">The optional filter.</param>
/// <param name="StartIndex">1-based index of the first resource; values below 1 count as 1.</param>
/// <param name="Count">Page size; clamped to the protocol maximum.</param>
/// <param name="WithMembers">False when the client sent <c>excludedAttributes=members</c>.</param>
public sealed record ScimListGroupsQuery(Guid OrgId, ScimGroupFilter? Filter, int StartIndex, int Count, bool WithMembers) : IRequest<ScimGroupPage>;
