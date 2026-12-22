using System.Buffers.Text;
using System.Globalization;
using System.Text;
using wa.domain.Transfers;

namespace wa.application.UseCases.Albums;

/// <summary>Opaque cursor of the album item list (TA-4.1.4): base64url of <c>v1:{sortOrder}</c>.</summary>
public static class AlbumItemCursor
{
    private const string Prefix = "v1:";

    /// <summary>Encodes the sort order of the last item of a page.</summary>
    /// <param name="sortOrder">SortOrder of the last item.</param>
    /// <returns>The cursor text.</returns>
    public static string Encode(int sortOrder)
        => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(Prefix + sortOrder.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Decodes a cursor.</summary>
    /// <param name="cursor">The cursor text from the query string.</param>
    /// <returns>The sort order after which the next page starts.</returns>
    /// <exception cref="CursorFormatException">The cursor is not one this API issued.</exception>
    public static int Decode(string cursor)
    {
        try
        {
            var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
            if (text.StartsWith(Prefix, StringComparison.Ordinal)
                && int.TryParse(text.AsSpan(Prefix.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var sortOrder))
                return sortOrder;
        }
        catch (FormatException)
        {
        }

        throw new CursorFormatException("cursor is not valid.");
    }
}
