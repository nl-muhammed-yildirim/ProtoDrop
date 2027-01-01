using System.Globalization;
using System.Text.Json;
using wa.application.UseCases.Scim;
using wa.domain.Scim;

namespace wa.api.Endpoints;

/// <summary>US-039-01 (D11): the JSON side of the SCIM User protocol. Parses request bodies and builds response bodies; the rules live in the application layer.</summary>
internal static class ScimUserJson
{
    /// <summary>Reads the body of a POST or PUT.</summary>
    /// <param name="root">The parsed body.</param>
    /// <param name="write">The parsed attributes when the result is true.</param>
    /// <param name="error">Detail text when the result is false; never echoes body values.</param>
    /// <returns>True when the body holds a usable User resource.</returns>
    public static bool TryReadUser(JsonElement root, out ScimUserWrite? write, out string error)
    {
        write = null;
        error = string.Empty;
        if (root.ValueKind != JsonValueKind.Object) { error = "The body must be a JSON object."; return false; }
        if (!HasSchema(root, ScimProtocol.UserSchema)) { error = "schemas must contain the User schema."; return false; }
        if (!TryString(root, "userName", out var userName) || string.IsNullOrWhiteSpace(userName)) { error = "userName is required."; return false; }
        if (!TryString(root, "externalId", out var externalId)) { error = "externalId must be a string."; return false; }
        if (!TryString(root, "displayName", out var displayName)) { error = "displayName must be a string."; return false; }

        string? given = null, family = null;
        if (root.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.Object)
        {
            if (!TryString(name, "givenName", out given) || !TryString(name, "familyName", out family)) { error = "name parts must be strings."; return false; }
        }

        string? workEmail = root.TryGetProperty("emails", out var emails) ? ScimEmails.Pick(emails) : null;
        var active = true;
        if (root.TryGetProperty("active", out var a) && a.ValueKind != JsonValueKind.Null)
        {
            if (a.ValueKind == JsonValueKind.True) active = true;
            else if (a.ValueKind == JsonValueKind.False) active = false;
            else if (a.ValueKind == JsonValueKind.String && string.Equals(a.GetString(), "true", StringComparison.OrdinalIgnoreCase)) active = true;
            else if (a.ValueKind == JsonValueKind.String && string.Equals(a.GetString(), "false", StringComparison.OrdinalIgnoreCase)) active = false;
            else { error = "active must be true or false."; return false; }
        }

        write = new ScimUserWrite(userName!.Trim(), externalId, displayName, given, family, workEmail, active);
        return true;
    }

    /// <summary>Reads the body of a PATCH.</summary>
    /// <param name="root">The parsed body.</param>
    /// <param name="ops">The operations when the result is true.</param>
    /// <param name="error">Detail text when the result is false.</param>
    /// <returns>True when the body is a PatchOp message with at least one usable operation.</returns>
    public static bool TryReadPatch(JsonElement root, out IReadOnlyList<ScimPatchOperation> ops, out string error)
    {
        ops = [];
        error = string.Empty;
        if (root.ValueKind != JsonValueKind.Object) { error = "The body must be a JSON object."; return false; }
        if (!HasSchema(root, ScimProtocol.PatchOpSchema)) { error = "schemas must contain the PatchOp schema."; return false; }
        if (!root.TryGetProperty("Operations", out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0) { error = "Operations must be a non-empty array."; return false; }

        var list = new List<ScimPatchOperation>();
        foreach (var o in arr.EnumerateArray())
        {
            if (o.ValueKind != JsonValueKind.Object || !TryString(o, "op", out var op) || op is null) { error = "Every operation needs an op."; return false; }
            op = op.ToLowerInvariant();
            if (op is not ("add" or "replace" or "remove")) { error = "op must be add, replace or remove."; return false; }
            if (!TryString(o, "path", out var path)) { error = "path must be a string."; return false; }
            JsonElement? value = o.TryGetProperty("value", out var v) ? v.Clone() : null;
            list.Add(new ScimPatchOperation(op, string.IsNullOrWhiteSpace(path) ? null : path, value));
        }

        ops = list;
        return true;
    }

    /// <summary>Builds the JSON body of one User resource. Null members are omitted.</summary>
    /// <param name="r">The stored resource.</param>
    /// <param name="location">The absolute URL of the resource.</param>
    /// <returns>An object that serializes to the RFC 7643 User representation.</returns>
    public static Dictionary<string, object?> Write(ScimUserResource r, string location)
    {
        ArgumentNullException.ThrowIfNull(r);
        var body = new Dictionary<string, object?>
        {
            ["schemas"] = new[] { ScimProtocol.UserSchema },
            ["id"] = r.Id.ToString("D", CultureInfo.InvariantCulture),
        };
        if (r.ExternalId is not null) body["externalId"] = r.ExternalId;
        body["userName"] = r.UserName;
        if (r.DisplayName is not null) body["displayName"] = r.DisplayName;
        if (r.GivenName is not null || r.FamilyName is not null)
        {
            var name = new Dictionary<string, object?>();
            if (r.GivenName is not null) name["givenName"] = r.GivenName;
            if (r.FamilyName is not null) name["familyName"] = r.FamilyName;
            body["name"] = name;
        }

        if (r.WorkEmail is not null) body["emails"] = new[] { new Dictionary<string, object?> { ["value"] = r.WorkEmail, ["type"] = "work", ["primary"] = true } };
        body["active"] = r.Active;
        body["meta"] = new Dictionary<string, object?>
        {
            ["resourceType"] = "User",
            ["created"] = Iso(r.CreatedAtUtc),
            ["lastModified"] = Iso(r.UpdatedAtUtc),
            ["location"] = location,
        };
        return body;
    }

    /// <summary>Builds the JSON body of a list response.</summary>
    /// <param name="p">The page.</param>
    /// <param name="location">Maps a resource id to its absolute URL.</param>
    /// <returns>An object that serializes to an RFC 7644 ListResponse.</returns>
    public static Dictionary<string, object?> List(ScimUserPage p, Func<Guid, string> location)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(location);
        return new Dictionary<string, object?>
        {
            ["schemas"] = new[] { ScimProtocol.ListResponseSchema },
            ["totalResults"] = p.TotalResults,
            ["startIndex"] = p.StartIndex,
            ["itemsPerPage"] = p.Resources.Count,
            ["Resources"] = p.Resources.Select(r => Write(r, location(r.Id))).ToList(),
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

    // A missing or null member reads as null; any other non-string member is a failure.
    private static bool TryString(JsonElement obj, string name, out string? value)
    {
        value = null;
        if (!obj.TryGetProperty(name, out var p) || p.ValueKind == JsonValueKind.Null) return true;
        if (p.ValueKind != JsonValueKind.String) return false;
        value = p.GetString();
        return true;
    }
}
