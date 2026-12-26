using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.UseCases.Transfers;
using wa.domain.Correlation;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-033-01: fire-and-forget signed POST to the f-zip final-document trigger (same config keys as the zip triggers). A failure is non-fatal:
/// the owner's next poll fires it again.
/// </summary>
/// <param name="config">Configuration source for the zip function URL and signing key.</param>
/// <param name="logger">Logger for trigger warnings and failures.</param>
public sealed partial class DocumentFinalTrigger(IConfiguration config, ILogger<DocumentFinalTrigger> logger) : IDocumentFinalTrigger
{
    private readonly IConfiguration _config = config;
    private readonly ILogger<DocumentFinalTrigger> _logger = logger;

    /// <inheritdoc />
    public void Fire(Guid documentId)
        => _ = Task.Run(() => TriggerAsync(documentId), CancellationToken.None); // intentionally not tied to a request token: the trigger must outlive the request

    private async Task TriggerAsync(Guid documentId)
    {
        try
        {
            var baseUrl = _config["Wa:ZipFunction:BaseUrl"];
            if (string.IsNullOrEmpty(baseUrl))
            {
                LogBaseUrlNotConfigured(_logger, documentId);
                return;
            }

            var signKey = _config["Wa:Zip:SignKey"] ?? string.Empty;
            using var httpClient = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, ZipHandOff.BuildDocumentFinalTriggerUrl(baseUrl, documentId));
            request.Headers.Add("x-zip-sign", signKey);
            request.Headers.Add("traceparent", CorrelationContext.CurrentRequest?.ToHeader() ?? W3CTraceParser.New().ToHeader());

            await httpClient.SendAsync(request, CancellationToken.None);
        }
        catch (Exception ex)
        {
            LogTriggerFailed(_logger, ex, documentId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Wa:ZipFunction:BaseUrl not configured — cannot trigger final document for {DocumentId}")]
    private static partial void LogBaseUrlNotConfigured(ILogger logger, Guid documentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to trigger final document generation for {DocumentId}")]
    private static partial void LogTriggerFailed(ILogger logger, Exception exception, Guid documentId);
}
