using System.Text;

namespace wa.domain.Collections;

/// <summary>
/// Pure text rules for collection titles and descriptions (FR-025-1, EC-025-3). Lengths are checked by the caller in UTF-16
/// code units after normalization, which matches both the NVARCHAR width and the browser's maxlength.
/// </summary>
public static class CollectionText
{
    /// <summary>Normalizes a title: each run of CR/LF becomes one space, then the text is trimmed. Emojis are untouched.</summary>
    /// <param name="title">The raw title; may be null.</param>
    /// <returns>The normalized title; empty when nothing remains.</returns>
    public static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrEmpty(title)) return string.Empty;

        var sb = new StringBuilder(title.Length);
        var inBreak = false;
        foreach (var c in title)
        {
            if (c is '\r' or '\n')
            {
                if (!inBreak) sb.Append(' ');
                inBreak = true;
            }
            else
            {
                inBreak = false;
                sb.Append(c);
            }
        }
        return sb.ToString().Trim();
    }

    /// <summary>Normalizes a description: CRLF and CR become LF (multi-line is allowed), then the text is trimmed.</summary>
    /// <param name="description">The raw description; may be null.</param>
    /// <returns>The normalized description, or null when nothing remains.</returns>
    public static string? NormalizeDescription(string? description)
    {
        if (string.IsNullOrEmpty(description)) return null;

        var text = description.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        return text.Length == 0 ? null : text;
    }
}
