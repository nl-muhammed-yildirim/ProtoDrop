using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Deletes a SCIM group (US-039-02); its member rows go with it.</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="OrgSlug">Organization slug.</param>
/// <param name="Id">The SCIM group id.</param>
public sealed record ScimDeleteGroupCommand(Guid OrgId, string OrgSlug, Guid Id) : IRequest<Unit>;
