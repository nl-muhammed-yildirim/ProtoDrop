using System.Text.Json;

namespace wa.api.Endpoints;

/// <summary>
/// US-039-03 (D1): writes the RFC 7644 error body that SCIM clients (Entra) expect. SCIM routes use this writer instead of Problem+JSON
/// (TA-4.1.3 keeps one error writer per surface).
/// </summary>
public static class ScimErrorWriter
{
    /// <summary>Media type of every SCIM body.</summary>
    public const string ContentType = "application/scim+json";

    /// <summary>The RFC 7644 error schema URN.</summary>
    public const string ErrorSchema = "urn:ietf:params:scim:api:messages:2.0:Error";

    /// <summary>Writes a SCIM error response.</summary>
    /// <param name="response">The response to write to.</param>
    /// <param name="status">The HTTP status.</param>
    /// <param name="detail">Human-readable detail; never a secret.</param>
    /// <param name="ct">Token that cancels the write.</param>
    /// <returns>A task that completes when the body is written.</returns>
    public static async Task WriteAsync(HttpResponse response, int status, string detail, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.StatusCode = status;
        response.ContentType = ContentType;
        var body = JsonSerializer.Serialize(new { schemas = new[] { ErrorSchema }, status = status.ToString(System.Globalization.CultureInfo.InvariantCulture), detail });
        await response.WriteAsync(body, ct);
    }
}
