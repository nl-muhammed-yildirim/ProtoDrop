using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Transfers;
using wa.domain.Correlation;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-027-02 (TA-4.2 #33): owner-only per-entry zip. Not owned, unknown or empty entries are NotFound; a total over the owner plan's
/// MAX_ZIP_SIZE is TooLarge; an existing zip gets a 30-minute read URL; otherwise f-zip is triggered (fire-and-forget) and the
/// caller polls (Generating).
/// </summary>
/// <param name="source">Reads the entry's owner, owner plan and files.</param>
/// <param name="limits">Provider of the owner plan's limits.</param>
/// <param name="blobStore">Blob store used to check whether the zip exists.</param>
/// <param name="minter">Mints the 30-minute read URL of the zip.</param>
/// <param name="config">Configuration source for the zip function URL and signing key.</param>
/// <param name="logger">Logger for zip-trigger warnings and failures.</param>
public sealed partial class GetEntryZipUrlHandler(
    ICollectionEntryZipSource source,
    ILimitsProvider limits,
    IBlobStore blobStore,
    ICollectionZipSasMinter minter,
    IConfiguration config,
    ILogger<GetEntryZipUrlHandler> logger) : IRequestHandler<GetEntryZipUrlQuery, EntryZipResult>
{
    /// <summary>Seconds the client waits between polls (TA-7.2 step 5, same as the transfer zip).</summary>
    private const int PollAfterSec = 2;

    private readonly ICollectionEntryZipSource _source = source;
    private readonly ILimitsProvider _limits = limits;
    private readonly IBlobStore _blobStore = blobStore;
    private readonly ICollectionZipSasMinter _minter = minter;
    private readonly IConfiguration _config = config;
    private readonly ILogger<GetEntryZipUrlHandler> _logger = logger;

    /// <inheritdoc />
    public async Task<EntryZipResult> Handle(GetEntryZipUrlQuery request, CancellationToken cancellationToken)
    {
        var src = await _source.GetAsync(request.CollectionId, request.EntryId, cancellationToken);
        if (src is null || src.OwnerAppUserId != request.OwnerId || src.Files.Count == 0)
            return new EntryZipResult(EntryZipState.NotFound);

        var planLimits = await _limits.Resolve(src.OwnerPlanCode ?? ILimitsProvider.GuestPlanCode, cancellationToken);
        if (src.Files.Sum(f => f.SizeBytes) > planLimits.MaxZipSize)
            return new EntryZipResult(EntryZipState.TooLarge);

        var zipPath = BlobPaths.CollectionEntryZip(request.CollectionId, request.EntryId);
        bool zipExists;
        try
        {
            zipExists = await _blobStore.ExistsAsync(zipPath, cancellationToken);
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 503)
        {
            return new EntryZipResult(EntryZipState.StorageUnavailable);
        }

        if (zipExists)
            return new EntryZipResult(EntryZipState.Ok, Url: _minter.MintCollectionEntryZip(request.CollectionId, request.EntryId));

        _ = Task.Run(() => TriggerAsync(request.CollectionId, request.EntryId, cancellationToken), CancellationToken.None); // intentionally not tied to the request token: the zip trigger must outlive the request
        return new EntryZipResult(EntryZipState.Generating, PollAfterSec: PollAfterSec);
    }

    /// <summary>Fire-and-forget HTTP POST to the f-zip entry trigger; failure is non-fatal because the next poll re-posts.</summary>
    private async Task TriggerAsync(Guid collectionId, Guid entryId, CancellationToken cancellationToken)
    {
        try
        {
            var baseUrl = _config["Wa:ZipFunction:BaseUrl"];
            if (string.IsNullOrEmpty(baseUrl))
            {
                LogZipBaseUrlNotConfigured(_logger, entryId);
                return;
            }

            var signKey = _config["Wa:Zip:SignKey"] ?? string.Empty;
            using var httpClient = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, ZipHandOff.BuildEntryTriggerUrl(baseUrl, collectionId, entryId));
            request.Headers.Add("x-zip-sign", signKey);
            request.Headers.Add("traceparent", CorrelationContext.CurrentRequest?.ToHeader() ?? W3CTraceParser.New().ToHeader());

            await httpClient.SendAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            LogZipTriggerFailed(_logger, ex, entryId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Wa:ZipFunction:BaseUrl not configured — cannot trigger zip generation for entry {EntryId}")]
    private static partial void LogZipBaseUrlNotConfigured(ILogger logger, Guid entryId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to trigger zip generation for entry {EntryId}")]
    private static partial void LogZipTriggerFailed(ILogger logger, Exception exception, Guid entryId);
}
