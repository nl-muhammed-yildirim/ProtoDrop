using System.Text.Json;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-01 (D3): chooses the one email ProtoDrop stores from a SCIM <c>emails</c> array.</summary>
public static class ScimEmails
{
    /// <summary>Picks the work email, else the primary one, else the first one.</summary>
    /// <param name="emails">A JSON array of email objects; elements that are not objects with a string <c>value</c> are skipped.</param>
    /// <returns>The chosen value, or null when the array holds none.</returns>
    public static string? Pick(JsonElement emails)
    {
        if (emails.ValueKind != JsonValueKind.Array) return null;
        string? primary = null, first = null;
        foreach (var e in emails.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.String) continue;
            var text = value.GetString();
            if (string.IsNullOrEmpty(text)) continue;
            first ??= text;
            if (e.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && string.Equals(type.GetString(), "work", StringComparison.OrdinalIgnoreCase)) return text;
            if (primary is null && e.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True) primary = text;
        }

        return primary ?? first;
    }
}
