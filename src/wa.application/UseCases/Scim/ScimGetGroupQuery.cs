using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Reads one SCIM group (US-039-02).</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="Id">The SCIM group id.</param>
/// <param name="WithMembers">False when the client sent <c>excludedAttributes=members</c>.</param>
public sealed record ScimGetGroupQuery(Guid OrgId, Guid Id, bool WithMembers) : IRequest<ScimGroupResource>;
