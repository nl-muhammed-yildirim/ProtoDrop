using System.Text.Json;

namespace wa.application.UseCases.Organizations;

/// <summary>T-040-01-04: HTTP body of the rename-organization route (TA-4.2 #58). Only the name can change; a region key, whatever its value, is refused.</summary>
/// <param name="Name">New organization name; null when absent.</param>
/// <param name="Region">The raw <c>region</c> value: <see cref="JsonValueKind.Undefined"/> when the key is absent, any other kind when it is present (FR-041-3).</param>
public sealed record UpdateOrganizationRequest(string? Name, JsonElement Region)
{
    /// <summary>Tells whether the body carried a <c>region</c> key.</summary>
    /// <returns>True when the key is present, with any value including null.</returns>
    public bool HasRegion() => Region.ValueKind != JsonValueKind.Undefined;
}
