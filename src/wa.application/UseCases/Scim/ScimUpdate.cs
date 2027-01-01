namespace wa.application.UseCases.Scim;

/// <summary>US-039-01: input of <see cref="IScimUserStore.UpdateAsync"/>.</summary>
/// <param name="OrgId">The organization that owns the resource.</param>
/// <param name="OrgSlug">Organization slug; it names the audit actor.</param>
/// <param name="Id">The SCIM resource id.</param>
/// <param name="Apply">Maps the stored attributes to the new ones. The store calls it once, under its row locks, so PATCH works on committed values.</param>
/// <param name="NowUtc">Time of the request.</param>
public sealed record ScimUpdate(Guid OrgId, string OrgSlug, Guid Id, Func<ScimUserWrite, ScimUserWrite> Apply, DateTime NowUtc);
