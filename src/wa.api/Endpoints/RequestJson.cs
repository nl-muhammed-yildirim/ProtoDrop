using System.Text.Json;
using wa.api.Middleware;
using wa.application.UseCases.Transfers;
using wa.domain.Errors;

namespace wa.api.Endpoints;

/// <summary>
/// TA-4.1.3: the one place where a hand-parsed request body becomes values. A body that cannot be read answers 400 VALIDATION with a constant text.
/// Only the parse runs inside the catch, so a <see cref="JsonException"/> from a handler (for example broken stored data) stays a 500.
/// </summary>
internal static class RequestJson
{
    /// <summary>Parses a buffered request body and maps its root element; the JSON document is disposed on return, so <paramref name="map"/> must copy what it needs.</summary>
    /// <typeparam name="T">Type of the mapped values.</typeparam>
    /// <param name="body">The buffered request body, read from its start.</param>
    /// <param name="map">Reads the values from the root element; must materialize every list.</param>
    /// <returns>The mapped values.</returns>
    /// <exception cref="BusinessException">VALIDATION when the body is empty, is not JSON, or does not have the expected shape.</exception>
    public static T Parse<T>(MemoryStream body, Func<JsonElement, T> map)
    {
        body.Position = 0;
        try
        {
            using var document = JsonDocument.Parse(body);
            return map(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or OverflowException)
        {
            // TA-9.4: no inner exception on purpose. The parser message can quote body text, so it must not travel with an exception that a later log line could write.
            throw new BusinessException(ProblemCodes.Validation, GlobalErrorMiddleware.UnreadableRequestDetails);
        }
    }

    /// <summary>Reads the <c>files</c> array of a finalize body (TA-4.2 #2 and #29). Throws on any wrong shape; call it only inside <see cref="Parse{T}"/>.</summary>
    /// <param name="root">Root element of the finalize body.</param>
    /// <returns>The listed files.</returns>
    /// <exception cref="FormatException">Thrown when a file name is null.</exception>
    public static List<FinalizeFile> FinalizeFiles(JsonElement root) =>
        root.GetProperty("files").EnumerateArray().Select(e => new FinalizeFile
        {
            FileId = Guid.Parse(e.GetProperty("fileId").GetString()!),
            Name = e.GetProperty("name").GetString() ?? throw new FormatException("A file name is null."),
            SizeBytes = e.GetProperty("sizeBytes").GetInt64(),
            ContentType = e.TryGetProperty("contentType", out var contentType) ? contentType.GetString() : null,
            Retries = e.TryGetProperty("retries", out var retries) ? retries.GetInt32() : 0
        }).ToList();
}
