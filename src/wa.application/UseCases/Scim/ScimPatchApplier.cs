using System.Text.Json;
using wa.domain.Scim;

namespace wa.application.UseCases.Scim;

/// <summary>
/// US-039-01 (D5, FR-039-4): applies SCIM PATCH operations to the stored attributes. Supported paths (case-insensitive): <c>active</c>,
/// <c>userName</c>, <c>displayName</c>, <c>externalId</c>, <c>name.givenName</c>, <c>name.familyName</c>, <c>emails[type eq "work"].value</c>
/// and <c>emails</c>. A path-less add or replace takes an object whose keys may be dotted paths (Entra). Other paths are ignored.
/// </summary>
public static class ScimPatchApplier
{
    private const string WorkEmailPath = "emails[typeeq\"work\"].value";

    /// <summary>Applies the operations in order.</summary>
    /// <param name="current">The stored attributes.</param>
    /// <param name="ops">The operations, in request order.</param>
    /// <returns>The new attributes; <paramref name="current"/> is not changed.</returns>
    /// <exception cref="ScimRequestException">An operation is not usable (400 <c>invalidValue</c>, <c>noTarget</c> or <c>mutability</c>).</exception>
    public static ScimUserWrite Apply(ScimUserWrite current, IReadOnlyList<ScimPatchOperation> ops)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(ops);
        var w = current;
        foreach (var op in ops)
        {
            if (op.Op == "remove")
            {
                if (op.Path is null) throw new ScimRequestException(400, "noTarget", "A remove operation needs a path.");
                w = Remove(w, op.Path);
                continue;
            }

            if (op.Value is null) throw ScimRequestException.InvalidValue("The operation needs a value.");
            w = op.Path is null ? ApplyObject(w, op.Value.Value) : Set(w, op.Path, op.Value.Value);
        }

        w.EnsureValid();
        return w;
    }

    private static ScimUserWrite ApplyObject(ScimUserWrite w, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw ScimRequestException.InvalidValue("A path-less operation needs an object value.");
        foreach (var p in value.EnumerateObject()) w = Set(w, p.Name, p.Value);
        return w;
    }

    private static ScimUserWrite Set(ScimUserWrite w, string path, JsonElement value) => Normalize(path) switch
    {
        "active" => w with { Active = ReadBool(value) },
        "username" => w with { UserName = ReadString(value) ?? throw ScimRequestException.InvalidValue("userName is required.") },
        "displayname" => w with { DisplayName = ReadString(value) },
        "externalid" => w with { ExternalId = ReadString(value) },
        "name.givenname" => w with { GivenName = ReadString(value) },
        "name.familyname" => w with { FamilyName = ReadString(value) },
        "name" => ApplyName(w, value),
        "emails" => w with { WorkEmail = ReadEmails(value) },
        WorkEmailPath => w with { WorkEmail = ReadString(value) },
        _ => w, // D5: unknown paths are ignored, the request still succeeds.
    };

    private static ScimUserWrite Remove(ScimUserWrite w, string path) => Normalize(path) switch
    {
        "username" => throw new ScimRequestException(400, "mutability", "userName cannot be removed."),
        "displayname" => w with { DisplayName = null },
        "externalid" => w with { ExternalId = null },
        "name.givenname" => w with { GivenName = null },
        "name.familyname" => w with { FamilyName = null },
        "name" => w with { GivenName = null, FamilyName = null },
        "emails" or WorkEmailPath => w with { WorkEmail = null },
        _ => w,
    };

    private static ScimUserWrite ApplyName(ScimUserWrite w, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw ScimRequestException.InvalidValue("name must be an object.");
        foreach (var p in value.EnumerateObject())
            w = Set(w, "name." + p.Name, p.Value);
        return w;
    }

    private static string Normalize(string path)
    {
        var p = path.Trim();
        var prefix = ScimProtocol.UserSchema + ":";
        if (p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) p = p[prefix.Length..];
        return p.Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
    }

    private static bool ReadBool(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        if (v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString();
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
        }

        throw ScimRequestException.InvalidValue("active must be true or false.");
    }

    private static string? ReadString(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String => v.GetString(),
        _ => throw ScimRequestException.InvalidValue("The value must be a string."),
    };

    private static string? ReadEmails(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.String) return v.GetString();
        if (v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.Array) throw ScimRequestException.InvalidValue("emails must be an array.");
        return ScimEmails.Pick(v);
    }
}
