using System.Globalization;
using System.Text.Json;
using wa.application.UseCases.Scim;
using wa.domain.Scim;

namespace wa.api.Endpoints;

/// <summary>US-039-02 (D11): the JSON side of the SCIM Group protocol. Parses request bodies and builds response bodies; the rules live in the application layer.</summary>
internal static class ScimGroupJson
{
    /// <summary>Reads the body of a POST.</summary>
    /// <param name="root">The parsed body.</param>
    /// <param name="write">The parsed attributes when the result is true.</param>
    /// <param name="error">Detail text when the result is false; never echoes body values.</param>
    /// <returns>True when the body holds a usable Group resource.</returns>
    public static bool TryReadGroup(JsonElement root, out ScimGroupWrite? write, out string error)
    {
        write = null;
        error = string.Empty;
        if (root.ValueKind != JsonValueKind.Object) { error = "The body must be a JSON object."; return false; }
        if (!HasSchema(root, ScimProtocol.GroupSchema)) { error = "schemas must contain the Group schema."; return false; }
        if (!root.TryGetProperty("displayName", out var name) || name.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(name.GetString())) { error = "displayName is required."; return false; }
        string? externalId = null;
        if (root.TryGetProperty("externalId", out var ext) && ext.ValueKind != JsonValueKind.Null)
        {
            if (ext.ValueKind != JsonValueKind.String) { error = "externalId must be a string."; return false; }
            externalId = ext.GetString();
        }

        var members = new List<Guid>();
        var seen = new HashSet<Guid>();
        if (root.TryGetProperty("members", out var arr) && arr.ValueKind != JsonValueKind.Null)
        {
            if (arr.ValueKind != JsonValueKind.Array) { error = "members must be an array."; return false; }
            foreach (var m in arr.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.String || !Guid.TryParse(v.GetString(), out var id))
                {
                    error = "A member value must be an id.";
                    return false;
                }

                if (seen.Add(id)) members.Add(id);
            }
        }

        write = new ScimGroupWrite(name.GetString()!.Trim(), externalId, members);
        return true;
    }

    /// <summary>Builds the JSON body of one Group resource. The member list is omitted when it was excluded. A member carries no name or email.</summary>
    /// <param name="r">The stored resource.</param>
    /// <param name="location">The absolute URL of the resource.</param>
    /// <param name="userLocation">Maps a SCIM user id to its absolute URL.</param>
    /// <returns>An object that serializes to the RFC 7643 Group representation.</returns>
    public static Dictionary<string, object?> Write(ScimGroupResource r, string location, Func<Guid, string> userLocation)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(userLocation);
        var body = new Dictionary<string, object?>
        {
            ["schemas"] = new[] { ScimProtocol.GroupSchema },
            ["id"] = r.Id.ToString("D", CultureInfo.InvariantCulture),
        };
        if (r.ExternalId is not null) body["externalId"] = r.ExternalId;
        body["displayName"] = r.DisplayName;
        if (r.Members is not null)
            body["members"] = r.Members.Select(m => new Dictionary<string, object?> { ["value"] = m.ToString("D", CultureInfo.InvariantCulture), ["$ref"] = userLocation(m) }).ToList();
        body["meta"] = new Dictionary<string, object?>
        {
            ["resourceType"] = "Group",
            ["created"] = Iso(r.CreatedAtUtc),
            ["lastModified"] = Iso(r.UpdatedAtUtc),
            ["location"] = location,
        };
        return body;
    }

    /// <summary>Builds the JSON body of a list response.</summary>
    /// <param name="p">The page.</param>
    /// <param name="location">Maps a group id to its absolute URL.</param>
    /// <param name="userLocation">Maps a SCIM user id to its absolute URL.</param>
    /// <returns>An object that serializes to an RFC 7644 ListResponse.</returns>
    public static Dictionary<string, object?> List(ScimGroupPage p, Func<Guid, string> location, Func<Guid, string> userLocation)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(location);
        return new Dictionary<string, object?>
        {
            ["schemas"] = new[] { ScimProtocol.ListResponseSchema },
            ["totalResults"] = p.TotalResults,
            ["startIndex"] = p.StartIndex,
            ["itemsPerPage"] = p.Resources.Count,
            ["Resources"] = p.Resources.Select(r => Write(r, location(r.Id), userLocation)).ToList(),
        };
    }

    private static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static bool HasSchema(JsonElement root, string urn)
    {
        if (!root.TryGetProperty("schemas", out var s) || s.ValueKind != JsonValueKind.Array) return false;
        foreach (var e in s.EnumerateArray())
            if (e.ValueKind == JsonValueKind.String && string.Equals(e.GetString(), urn, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
