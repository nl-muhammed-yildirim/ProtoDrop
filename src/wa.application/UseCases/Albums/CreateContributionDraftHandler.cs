using MediatR;
using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-01 (TA-4.2 #42): starts an upload into an album. Stateless like the transfer draft — no row is written. Checks the right to add,
/// then the owner's plan limits, storage quota and the album cap, then mints one staging upload URL per file.
/// </summary>
/// <param name="store">Persistence port.</param>
/// <param name="tokens">Token reader.</param>
/// <param name="ownerLimits">Resolves the owner's plan limits.</param>
/// <param name="transfers">Source of the owner's storage meter.</param>
/// <param name="minter">Mints the staging upload URL of each file.</param>
/// <param name="time">Clock source.</param>
public sealed class CreateContributionDraftHandler(
    IAlbumContributionStore store,
    ContributorLinkTokens tokens,
    IOwnerPlanLimits ownerLimits,
    ITransferStore transfers,
    IBlobSasMinter minter,
    TimeProvider time) : IRequestHandler<CreateContributionDraftCommand, ContributionDraftResult>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly ContributorLinkTokens _tokens = tokens;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;
    private readonly ITransferStore _transfers = transfers;
    private readonly IBlobSasMinter _minter = minter;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="AlbumContributionException">Not allowed to add, or the album is full.</exception>
    /// <exception cref="TransferSizeExceededException">The selection exceeds the owner's plan limits.</exception>
    /// <exception cref="StorageQuotaExceededException">The owner's storage quota would be passed.</exception>
    public async Task<ContributionDraftResult> Handle(CreateContributionDraftCommand request, CancellationToken cancellationToken)
    {
        var access = await AlbumContributionAccess.ForUploadAsync(
            _store, _tokens, request.AlbumId, request.ContributorToken, request.UserId, _time.GetUtcNow().UtcDateTime, cancellationToken);
        await AlbumUploadLimits.EnsureFitsAsync(
            access.Album, request.Files.Select(f => f.SizeBytes).ToList(), _ownerLimits, _transfers, _store, cancellationToken);

        var draftId = Guid.NewGuid();
        var files = new List<ContributionDraftFile>(request.Files.Count);
        foreach (var _ in request.Files)
        {
            // Fresh fileId per staged file — the canonical staging path is /staging/{draftId:N}/f/{fileId:N} (TA-3.5).
            var fileId = Guid.NewGuid();
            // The thumbnail slot lives in the same staging folder with the same 2 h SAS (no new TTL); the server checks it at finalize (D-39).
            var thumbFileId = Guid.NewGuid();
            files.Add(new ContributionDraftFile(
                fileId,
                _minter.MintDraftUpload(draftId.ToString("n"), fileId.ToString("n")),
                thumbFileId,
                _minter.MintDraftUpload(draftId.ToString("n"), thumbFileId.ToString("n"))));
        }

        return new ContributionDraftResult(draftId, 7200, files, AlbumItem.ThumbMaxBytes); // 7200 = TA-3.6's 2 h draft-upload TTL in seconds (constant, not a plan limit).
    }
}
