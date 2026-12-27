using System.Globalization;
using System.Text;
using wa.domain.Transfers;

namespace wa.application.UseCases.Organizations;

/// <summary>Opaque keyset cursor of the audit query (TA-4.1.4): base64 of <c>{atUtc:O}:{id}</c>.</summary>
public static class OrgAuditCursor
{
    /// <summary>Encodes the position of the last row of a page.</summary>
    /// <param name="atUtc">UTC instant of the row.</param>
    /// <param name="id">Id of the row.</param>
    /// <returns>The cursor string.</returns>
    public static string Encode(DateTime atUtc, long id) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{DateTime.SpecifyKind(atUtc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture)}:{id.ToString(CultureInfo.InvariantCulture)}"));

    /// <summary>Decodes a cursor.</summary>
    /// <param name="cursor">The cursor string from a previous page.</param>
    /// <returns>The row position the next page starts after.</returns>
    /// <exception cref="CursorFormatException">The cursor is not a cursor this API issued.</exception>
    public static (DateTime AtUtc, long Id) Decode(string cursor)
    {
        string text;
        try
        {
            text = Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
        }
        catch (FormatException)
        {
            throw new CursorFormatException("The cursor is not valid.");
        }

        var split = text.LastIndexOf(':');
        if (split <= 0
            || !long.TryParse(text.AsSpan(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0
            || !DateTime.TryParseExact(text.AsSpan(0, split), "O", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
            throw new CursorFormatException("The cursor is not valid.");
        return (DateTime.SpecifyKind(at, DateTimeKind.Utc), id);
    }
}
