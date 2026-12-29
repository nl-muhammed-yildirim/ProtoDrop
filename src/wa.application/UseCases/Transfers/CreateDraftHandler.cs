using MediatR;
using wa.application.Limits;
using Microsoft.Extensions.Logging;
using wa.application.Ports;
using wa.application.Telemetry;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// TA-4.2a — the only business logic behind POST /api/v1/transfers/draft: resolve the request's plan limits via PlanContext (never literals), check the whole selection against MAX_TRANSFER_SIZE and per-file MAX_SINGLE_FILE, mint one staging SAS per file, emit upload_started once. With an optional DraftId the files are minted into that existing draft (new file ids only, no upload_started — US-064-05). Returns null when oversized — the endpoint throws BusinessException(ProblemCodes.TransferSizeExceeded) from there; no new tables/migrations (T-001-05).
/// </summary>
/// <param name="planContext">Accessor for the request's plan limits.</param>
/// <param name="minter">Mints the staging upload URL of each file.</param>
/// <param name="telemetry">Reporter for the <c>upload_started</c> event.</param>
/// <param name="logger">Logger used to warn when a draft selection is rejected.</param>
public sealed partial class CreateDraftHandler(
    IPlanContextAccessor planContext,
    IBlobSasMinter minter,
    WaTelemetryReporter telemetry,
    ILogger<CreateDraftHandler> logger) : IRequestHandler<CreateDraftCommand, CreateDraftResult>
{
    private readonly IPlanContextAccessor _planContext = planContext;
    private readonly IBlobSasMinter _minter = minter;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly ILogger<CreateDraftHandler> _logger = logger;

    /// <inheritdoc />
    public async Task<CreateDraftResult> Handle(CreateDraftCommand request, CancellationToken cancellationToken)
    {
        Guid? joinedDraft = null;
        if (request.DraftId is not null)
        {
            // Read as text: the wire form has no dashes and System.Text.Json does not read that form for a Guid. Parsed before the size check so a bad id is 400, not 422.
            if (!Guid.TryParse(request.DraftId, out var parsed) || parsed == Guid.Empty)
                throw new TransferValidationException("draftId is not a valid draft id.");
            joinedDraft = parsed;
        }

        // FR-040-8 / US-040-04: an org member's draft gets the workspace plan's limits unless the sender picked a personal send.
        var workspace = request.Personal ? null : await _planContext.GetSendingWorkspaceAsync(cancellationToken);
        var plan = await _planContext.GetForWorkspaceAsync(workspace?.WorkspaceId, cancellationToken);
        if (plan.SendsDisabled) throw new WorkspaceDisabledException(); // US-043-02 (EC-043-5)
        var free = plan.Limits; // FR-020-1: the session's plan (guests resolve to Free via the accessor); DB failure / unknown plan propagate (AC-053-4, EC-053-3).

        long totalBytes = 0;
        foreach (var file in request.Files)
            totalBytes += file.SizeBytes;

        bool oversizedTotal = totalBytes > free.MaxTransferSize; // strict: exactly-at-limit passes (boundary pinned in unit tests).
        int overIndex = -1;
        for (int i = 0; i < request.Files.Count; i++)
        {
            if (request.Files[i].SizeBytes <= free.MaxSingleFile) continue;
            overIndex = i;
            break;
        }

        if (oversizedTotal || overIndex >= 0)
        {
            // TA-9.4: file names never enter a log line raw — SHA-256 slot via the reporter's PII transform.
            var detail = overIndex < 0
                ? $"total {totalBytes} exceeds transfer limit {free.MaxTransferSize}"
                : $"file '{_telemetry.FileNameSlot(request.Files[overIndex].Name)}' is {request.Files[overIndex].SizeBytes} bytes, limit is {free.MaxSingleFile}";
            LogDraftRejected(_logger, detail);

            throw new TransferSizeExceededException(
                totalBytes, free.MaxTransferSize,
                overIndex >= 0 ? request.Files[overIndex].SizeBytes : 0,
                free.MaxSingleFile);
        }

        var draftId = joinedDraft ?? Guid.NewGuid();
        var files = new List<DraftFile>(request.Files.Count);
        foreach (var file in request.Files)
        {
            // Fresh fileId per staged file — the canonical staging path is /staging/{draftId:N}/f/{fileId:N} (TA-3.5).
            var fileId = Guid.NewGuid();
            files.Add(new DraftFile(fileId, _minter.MintDraftUpload(draftId.ToString("n"), fileId.ToString("n"))));
        }

        // TA-10.2 closed name upload_started with the PII-safe attribution enum — the only event this use case emits (T-056's pipeline pins LogEvent's template).
        if (joinedDraft is null)
            _telemetry.UploadStarted(workspace is not null);

        return new CreateDraftResult(draftId, 7200, files); // 7200 = TA-3.6's 2 h draft-upload TTL in seconds (constant, not a plan limit).
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Draft rejected: {Detail}")]
    private static partial void LogDraftRejected(ILogger logger, string detail);
}
