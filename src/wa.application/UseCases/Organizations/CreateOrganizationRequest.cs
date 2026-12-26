namespace wa.application.UseCases.Organizations;

/// <summary>HTTP body of <c>POST /api/v1/orgs</c> (F-ENT-003).</summary>
/// <param name="Name">Organization name; required after normalization.</param>
/// <param name="Slug">Optional slug; derived from the name when absent.</param>
/// <param name="Region">Optional region; only the EU value is accepted (D-41).</param>
public sealed record CreateOrganizationRequest(string? Name, string? Slug, string? Region);
