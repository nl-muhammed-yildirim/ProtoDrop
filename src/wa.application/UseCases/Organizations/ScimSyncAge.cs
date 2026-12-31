namespace wa.application.UseCases.Organizations;

/// <summary>One organization with an active SCIM secret and its last successful sync (US-039-03).</summary>
/// <param name="OrgSlug">The organization slug.</param>
/// <param name="LastSyncAtUtc">UTC instant of the last successful sync.</param>
public sealed record ScimSyncAge(string OrgSlug, DateTime LastSyncAtUtc);
