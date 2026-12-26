using System.Globalization;
using System.Text;

namespace wa.domain.Organizations;

/// <summary>Pure slug rules for organizations (FR-040-1): 3 to 32 chars of <c>a-z0-9-</c>, suggestions for a taken slug (EC-040-5).</summary>
public static class OrgSlug
{
    private static readonly string[] SuggestionSuffixes = ["files", "1", "eu", "2", "3", "4", "5", "6", "7", "8", "9"];

    /// <summary>Normalizes a typed slug: trims, lowercases, turns each whitespace run into one hyphen, collapses hyphen runs, trims hyphens.</summary>
    /// <param name="slug">The raw slug; may be null.</param>
    /// <returns>The normalized text; empty when nothing remains. It may still be invalid.</returns>
    public static string Normalize(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return string.Empty;

        var sb = new StringBuilder(slug.Length);
        foreach (var c in slug.Trim().ToLowerInvariant())
            sb.Append(char.IsWhiteSpace(c) ? '-' : c);
        return CollapseHyphens(sb.ToString());
    }

    /// <summary>Derives a slug from an organization name: normalizes, drops every char outside <c>a-z0-9-</c>, collapses hyphens and cuts to the maximum length.</summary>
    /// <param name="name">The organization name; may be null.</param>
    /// <returns>The derived text; empty when nothing remains. It may be shorter than the minimum length.</returns>
    public static string FromName(string? name)
    {
        var sb = new StringBuilder();
        foreach (var c in Normalize(name))
            if (IsSlugChar(c)) sb.Append(c);

        var text = CollapseHyphens(sb.ToString());
        if (text.Length > Organization.SlugMaxLength)
            text = text[..Organization.SlugMaxLength].TrimEnd('-');
        return text;
    }

    /// <summary>Checks the slug rule: 3 to 32 chars, only <c>a-z0-9-</c>.</summary>
    /// <param name="slug">The slug to check.</param>
    /// <returns><see langword="true"/> when the slug is valid.</returns>
    public static bool IsValid(string? slug) =>
        slug is { Length: >= Organization.SlugMinLength and <= Organization.SlugMaxLength } && slug.All(IsSlugChar);

    /// <summary>Suggestion order for a taken slug: <c>-files</c>, <c>-1</c>, <c>-eu</c>, then <c>-2</c> to <c>-9</c>. Each is a valid slug of at most 32 chars.</summary>
    /// <param name="slug">The taken slug.</param>
    /// <returns>The candidates, in suggestion order.</returns>
    public static IReadOnlyList<string> Candidates(string slug)
    {
        ArgumentNullException.ThrowIfNull(slug);
        var result = new List<string>(SuggestionSuffixes.Length);
        foreach (var suffix in SuggestionSuffixes)
        {
            var room = Organization.SlugMaxLength - suffix.Length - 1;
            var b = (slug.Length > room ? slug[..room] : slug).TrimEnd('-');
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{b}-{suffix}");
            if (IsValid(candidate)) result.Add(candidate);
        }
        return result;
    }

    private static bool IsSlugChar(char c) => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-';

    private static string CollapseHyphens(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            if (c != '-' || sb.Length == 0 || sb[^1] != '-') sb.Append(c);
        return sb.ToString().Trim('-');
    }
}
