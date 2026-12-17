using System.Text.Json;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// Single construction site of the TA-4.2#2 (finalize) and TA-4.2#3 (send) 201 wire bodies. The endpoint returns the string and the
/// handler stores the very same string in the idempotency key row, so the first answer and every replay are byte-identical (TA-4.1.5).
/// </summary>
public static class TransferWireBodies
{
    /// <summary>Builds the finalize 201 body (TA-4.2#2).</summary>
    /// <param name="result">The finalize outcome.</param>
    /// <returns>The camelCase JSON body.</returns>
    public static string Finalize(FinalizeTransferResult result) =>
        JsonSerializer.Serialize(new { id = result.TransferId.ToString("n"), linkId = result.LinkId, publicUrl = result.PublicUrl, status = "Draft", expiresAt = result.ExpiresAtUtc, totalBytes = result.TotalBytes, files = result.Files.Select(f => new { id = f.FileId.ToString("n"), name = f.Name, sizeBytes = f.SizeBytes, contentType = f.ContentType }) }, JsonSerializerOptions.Web);

    /// <summary>Builds the send 201 body (TA-4.2#3).</summary>
    /// <param name="result">The send outcome.</param>
    /// <returns>The camelCase JSON body.</returns>
    public static string Send(SendTransferResult result) =>
        JsonSerializer.Serialize(new { id = result.TransferId.ToString("n"), linkId = result.LinkId, status = result.Status == wa.domain.TransferStatus.Scheduled ? "Scheduled" : "Active", expiresAt = result.ExpiresAtUtc, totalBytes = result.TotalBytes, fileCount = result.FileCount, recipients = result.Recipients, scheduledSendAt = result.ScheduledSendAtUtc }, JsonSerializerOptions.Web);
}
