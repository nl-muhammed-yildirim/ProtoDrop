namespace wa.application.UseCases.Scim;

/// <summary>US-039-01 (FR-039-7): one page of a list request.</summary>
/// <param name="TotalResults">Number of resources that match the filter.</param>
/// <param name="StartIndex">1-based index of the first resource on the page.</param>
/// <param name="Resources">The resources of this page.</param>
public sealed record ScimUserPage(int TotalResults, int StartIndex, IReadOnlyList<ScimUserResource> Resources);
