using System.Text;
using wa.application.UseCases.Scim;

namespace wa.api.Endpoints;

/// <summary>US-039-01 (D3): hand-written scanner for the only filter forms ProtoDrop supports, <c>userName eq "x"</c> and <c>externalId eq "x"</c>. It uses no regular expression on user input.</summary>
internal static class ScimFilterParser
{
    /// <summary>Parses a <c>filter</c> query value.</summary>
    /// <param name="filter">The raw value; null or empty means no filter.</param>
    /// <param name="parsed">The filter, or null when none was sent.</param>
    /// <returns>False when the text is anything but an empty value or a supported filter (the endpoint answers 400 <c>invalidFilter</c>).</returns>
    public static bool TryParse(string? filter, out ScimUserFilter? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(filter)) return true;
        var i = 0;
        SkipSpaces(filter, ref i);
        var attrStart = i;
        while (i < filter.Length && char.IsAsciiLetter(filter[i])) i++;
        var attr = filter[attrStart..i];
        bool byExternal;
        if (string.Equals(attr, "userName", StringComparison.OrdinalIgnoreCase)) byExternal = false;
        else if (string.Equals(attr, "externalId", StringComparison.OrdinalIgnoreCase)) byExternal = true;
        else return false;

        var spaces = i;
        SkipSpaces(filter, ref i);
        if (i == spaces) return false;
        if (i + 2 > filter.Length || !string.Equals(filter.AsSpan(i, 2).ToString(), "eq", StringComparison.OrdinalIgnoreCase)) return false;
        i += 2;
        spaces = i;
        SkipSpaces(filter, ref i);
        if (i == spaces || i >= filter.Length || filter[i] != '"') return false;
        i++;

        var value = new StringBuilder();
        while (true)
        {
            if (i >= filter.Length) return false;
            var c = filter[i++];
            if (c == '"') break;
            if (c == '\\')
            {
                if (i >= filter.Length) return false;
                var n = filter[i++];
                if (n is not ('"' or '\\')) return false;
                value.Append(n);
            }
            else value.Append(c);
        }

        SkipSpaces(filter, ref i);
        if (i != filter.Length) return false;
        parsed = new ScimUserFilter(byExternal, value.ToString());
        return true;
    }

    private static void SkipSpaces(string s, ref int i)
    {
        while (i < s.Length && s[i] == ' ') i++;
    }
}
