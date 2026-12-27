using System.Globalization;
using System.Text;

namespace wa.application.UseCases.Organizations;

/// <summary>RFC 4180 writer of the audit export (FR-040-7): UTF-8 BOM, CRLF line ends, quotes doubled, embedded newlines kept inside quotes.</summary>
public static class OrgAuditCsv
{
    /// <summary>The header line, without its line end.</summary>
    public const string Header = "atUtc,actorEmail,action,entityType,entityId,ipHash,details";

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>Renders one row without its line end. Spreadsheet formula starters are neutralised (owner decision, 2026-12-27).</summary>
    /// <param name="row">The row. Actor email and details are PII (TA-9.4).</param>
    /// <returns>The CSV line.</returns>
    public static string Line(OrgAuditRow row) => string.Join(',',
        Field(DateTime.SpecifyKind(row.AtUtc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture), alwaysQuote: false),
        Field(row.ActorEmail, alwaysQuote: false),
        Field(row.Action, alwaysQuote: false),
        Field(row.EntityType, alwaysQuote: false),
        Field(row.EntityId?.ToString("n"), alwaysQuote: false),
        Field(row.IpHash, alwaysQuote: false),
        Field(row.DetailsJson, alwaysQuote: true));

    /// <summary>Writes the BOM, the header and one line per row. All writes are asynchronous.</summary>
    /// <param name="output">The destination stream; left open.</param>
    /// <param name="rows">The rows to write.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the last line is flushed.</returns>
    public static async Task WriteAsync(Stream output, IAsyncEnumerable<OrgAuditRow> rows, CancellationToken ct)
    {
        await output.WriteAsync(Bom, ct);
        await using var writer = new StreamWriter(output, new UTF8Encoding(false), -1, leaveOpen: true);
        await writer.WriteAsync((Header + "\r\n").AsMemory(), ct);
        await foreach (var row in rows.WithCancellation(ct))
            await writer.WriteAsync((Line(row) + "\r\n").AsMemory(), ct);
        await writer.FlushAsync(ct);
    }

    private static string Field(string? value, bool alwaysQuote)
    {
        if (value is null) return string.Empty;
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        var quote = alwaysQuote || value.AsSpan().IndexOfAny(",\"\r\n") >= 0;
        return quote ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}
