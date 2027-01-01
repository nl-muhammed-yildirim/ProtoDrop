using System.Text;
using System.Text.Json;
using wa.domain.Scim;

namespace wa.application.UseCases.Scim;

/// <summary>
/// US-039-02 (G5, FR-039-8): applies SCIM PATCH operations to a group. Supported paths (case-insensitive): <c>members</c>, <c>members[value eq "id"]</c>
/// (remove only), <c>displayName</c> and <c>externalId</c>. A path-less add or replace takes an object with any of those keys. Other paths are ignored.
/// The operations apply in order, so one request may hold several membership changes.
/// </summary>
public static class ScimGroupPatchApplier
{
    /// <summary>Applies the operations in order.</summary>
    /// <param name="current">The stored attributes.</param>
    /// <param name="ops">The operations, in request order.</param>
    /// <returns>The new attributes; <paramref name="current"/> is not changed.</returns>
    /// <exception cref="ScimRequestException">An operation is not usable (400 <c>invalidValue</c>, <c>noTarget</c>, <c>mutability</c> or <c>invalidFilter</c>).</exception>
    public static ScimGroupWrite Apply(ScimGroupWrite current, IReadOnlyList<ScimPatchOperation> ops)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(ops);
        var name = current.DisplayName;
        var external = current.ExternalId;
        var members = new MemberSet(current.Members);

        foreach (var op in ops)
        {
            if (op.Op == "remove")
            {
                if (op.Path is null) throw new ScimRequestException(400, "noTarget", "A remove operation needs a path.");
                Remove(op, ref external, members);
                continue;
            }

            if (op.Value is null) throw ScimRequestException.InvalidValue("The operation needs a value.");
            if (op.Path is null) ApplyObject(op.Op, op.Value.Value, ref name, ref external, members);
            else Set(op.Op, Normalize(op.Path), op.Value.Value, ref name, ref external, members);
        }

        var result = new ScimGroupWrite(name, external, members.ToList());
        result.EnsureValid();
        return result;
    }

    private static void ApplyObject(string op, JsonElement value, ref string name, ref string? external, MemberSet members)
    {
        if (value.ValueKind != JsonValueKind.Object) throw ScimRequestException.InvalidValue("A path-less operation needs an object value.");
        foreach (var p in value.EnumerateObject()) Set(op, Normalize(p.Name), p.Value, ref name, ref external, members);
    }

    private static void Set(string op, string path, JsonElement value, ref string name, ref string? external, MemberSet members)
    {
        switch (path)
        {
            case "displayname":
                name = value.ValueKind == JsonValueKind.String ? value.GetString()! : throw ScimRequestException.InvalidValue("displayName must be a string.");
                break;
            case "externalid":
                external = value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => value.GetString(),
                    _ => throw ScimRequestException.InvalidValue("externalId must be a string."),
                };
                break;
            case "members":
                var ids = ReadMembers(value);
                if (op == "replace") members.Clear();
                foreach (var id in ids) members.Add(id);
                break;
            default:
                break; // D5: unknown paths are ignored, the request still succeeds.
        }
    }

    private static void Remove(ScimPatchOperation op, ref string? external, MemberSet members)
    {
        var path = Normalize(op.Path!);
        switch (path)
        {
            case "displayname":
                throw new ScimRequestException(400, "mutability", "displayName cannot be removed.");
            case "externalid":
                external = null;
                break;
            case "members":
                if (op.Value is null || op.Value.Value.ValueKind == JsonValueKind.Null) members.Clear();
                else foreach (var id in ReadMembers(op.Value.Value)) members.Remove(id);
                break;
            default:
                var raw = StripPrefix(op.Path!.Trim());
                if (TryReadMemberFilter(raw, out var filtered)) members.Remove(filtered);
                else if (HasMembersFilterPrefix(raw)) throw new ScimRequestException(400, "invalidFilter", "The members filter is not supported. Use members[value eq \"id\"].");
                break;
        }
    }

    // members[value eq "id"]: scanned by hand, no regular expression on client input. The quote escapes are the ones of the list filter.
    private static bool TryReadMemberFilter(string path, out Guid id)
    {
        id = Guid.Empty;
        const string head = "members";
        if (!path.StartsWith(head, StringComparison.OrdinalIgnoreCase)) return false;
        var i = head.Length;
        Skip(path, ref i);
        if (i >= path.Length || path[i] != '[') return false;
        i++;
        Skip(path, ref i);
        if (i + 5 > path.Length || !string.Equals(path.AsSpan(i, 5).ToString(), "value", StringComparison.OrdinalIgnoreCase)) return false;
        i += 5;
        var spaces = i;
        Skip(path, ref i);
        if (i == spaces || i + 2 > path.Length || !string.Equals(path.AsSpan(i, 2).ToString(), "eq", StringComparison.OrdinalIgnoreCase)) return false;
        i += 2;
        spaces = i;
        Skip(path, ref i);
        if (i == spaces || i >= path.Length || path[i] != '"') return false;
        i++;
        var text = new StringBuilder();
        while (true)
        {
            if (i >= path.Length) return false;
            var c = path[i++];
            if (c == '"') break;
            if (c == '\\')
            {
                if (i >= path.Length) return false;
                var n = path[i++];
                if (n is not ('"' or '\\')) return false;
                text.Append(n);
            }
            else text.Append(c);
        }

        Skip(path, ref i);
        if (i >= path.Length || path[i] != ']') return false;
        i++;
        Skip(path, ref i);
        if (i != path.Length) return false;
        return Guid.TryParse(text.ToString(), out id) ? true : throw ScimRequestException.InvalidValue("A member value must be an id.");
    }

    // "members" then optional spaces then "[": the scanner accepts those spaces, so a filter that fails to parse must not fall through as an unknown path.
    private static bool HasMembersFilterPrefix(string path)
    {
        const string head = "members";
        if (!path.StartsWith(head, StringComparison.OrdinalIgnoreCase)) return false;
        var i = head.Length;
        Skip(path, ref i);
        return i < path.Length && path[i] == '[';
    }

    private static void Skip(string s, ref int i)
    {
        while (i < s.Length && s[i] == ' ') i++;
    }

    private static List<Guid> ReadMembers(JsonElement value)
    {
        var list = new List<Guid>();
        if (value.ValueKind == JsonValueKind.Null) return list;
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in value.EnumerateArray()) list.Add(ReadMember(e));
        }
        else list.Add(ReadMember(value));
        return list;
    }

    private static Guid ReadMember(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.String)
            throw ScimRequestException.InvalidValue("A member needs a value.");
        return Guid.TryParse(v.GetString(), out var id) ? id : throw ScimRequestException.InvalidValue("A member value must be an id.");
    }

    private static string StripPrefix(string path)
    {
        var prefix = ScimProtocol.GroupSchema + ":";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path[prefix.Length..] : path;
    }

    private static string Normalize(string path) => StripPrefix(path.Trim()).ToLowerInvariant();

    // Ordered member ids with O(1) membership tests. A removal only clears the set; the list is compacted once, in ToList.
    private sealed class MemberSet
    {
        private readonly List<Guid> _order = [];
        private readonly HashSet<Guid> _set = [];
        private bool _dirty;

        public MemberSet(IEnumerable<Guid> ids)
        {
            foreach (var id in ids) Add(id);
        }

        public void Add(Guid id)
        {
            if (_set.Add(id)) _order.Add(id);
        }

        public void Remove(Guid id)
        {
            if (_set.Remove(id)) _dirty = true;
        }

        public void Clear()
        {
            _set.Clear();
            _order.Clear();
            _dirty = false;
        }

        public List<Guid> ToList()
        {
            if (_dirty)
            {
                // A member removed and added again sits in the list twice: keep the first entry of each id that is still in the set.
                var seen = new HashSet<Guid>();
                _order.RemoveAll(id => !_set.Contains(id) || !seen.Add(id));
                _dirty = false;
            }

            return [.. _order];
        }
    }
}
