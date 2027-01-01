namespace wa.application.UseCases.Scim;

/// <summary>US-039-01: input of <see cref="IScimUserStore.CreateAsync"/>.</summary>
/// <param name="OrgId">The organization that owns the resource.</param>
/// <param name="OrgSlug">Organization slug; it names the audit actor.</param>
/// <param name="Write">The parsed user attributes.</param>
/// <param name="NowUtc">Time of the request.</param>
public sealed record ScimCreate(Guid OrgId, string OrgSlug, ScimUserWrite Write, DateTime NowUtc);
