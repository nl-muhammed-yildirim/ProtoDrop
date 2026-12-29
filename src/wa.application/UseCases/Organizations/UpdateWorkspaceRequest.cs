using System.Text.Json;

namespace wa.application.UseCases.Organizations;

/// <summary>US-043-02: HTTP body of the edit-workspace route. Every field is optional; an absent field is left unchanged.</summary>
/// <param name="Name">New workspace name, or null to keep it.</param>
/// <param name="Plan">New plan code, or null to keep it.</param>
/// <param name="LimitsOverrides">The full new override set: <see cref="JsonValueKind.Undefined"/> when absent (unchanged), <see cref="JsonValueKind.Null"/> to clear, otherwise a JSON object.</param>
public sealed record UpdateWorkspaceRequest(string? Name, string? Plan, JsonElement LimitsOverrides)
{
    /// <summary>Maps the three-way <see cref="LimitsOverrides"/> state to the command's JSON text.</summary>
    /// <returns>Null when absent (unchanged); <c>{}</c> when JSON null (clear); otherwise the raw JSON text.</returns>
    public string? LimitsOverridesJson() => LimitsOverrides.ValueKind switch
    {
        JsonValueKind.Undefined => null,
        JsonValueKind.Null => "{}",
        _ => LimitsOverrides.GetRawText()
    };
}
