namespace wa.application.UseCases.Scim;

/// <summary>US-039-02 (FR-039-7): one page of a group list request.</summary>
/// <param name="TotalResults">Number of resources that match the filter.</param>
/// <param name="StartIndex">1-based index of the first resource on the page.</param>
/// <param name="Resources">The resources of this page.</param>
public sealed record ScimGroupPage(int TotalResults, int StartIndex, IReadOnlyList<ScimGroupResource> Resources);
