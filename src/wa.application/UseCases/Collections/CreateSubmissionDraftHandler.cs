using MediatR;
using wa.application.Ports;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Collections;

/// <summary>
/// US-026-01 (FR-026-1/4/5, TA-4.2 #28): starts a submission. Stateless like the transfer draft — no row is written, so an abandoned draft leaves nothing
/// but staged blobs for the 24 h lifecycle (EC-026-4). Checks the selection against the <b>owner's</b> plan limits, then mints one staging upload URL per file.
/// A malformed or unknown link answers null; a closed collection refuses; an open or past-due one accepts (AC-026-5).
/// </summary>
/// <param name="store">Persistence port for submissions.</param>
/// <param name="ownerLimits">Resolves the collection owner's plan limits.</param>
/// <param name="minter">Mints the staging upload URL of each file.</param>
public sealed class CreateSubmissionDraftHandler(ISubmissionStore store, IOwnerPlanLimits ownerLimits, IBlobSasMinter minter)
    : IRequestHandler<CreateSubmissionDraftCommand, CreateDraftResult?>
{
    private readonly ISubmissionStore _store = store;
    private readonly IOwnerPlanLimits _ownerLimits = ownerLimits;
    private readonly IBlobSasMinter _minter = minter;

    /// <inheritdoc />
    /// <exception cref="CollectionClosedException">The collection is closed.</exception>
    /// <exception cref="CollectionFullException">The collection holds <see cref="Collection.MaxEntries"/> entries (D-37).</exception>
    /// <exception cref="TransferSizeExceededException">The selection exceeds the owner's plan limits.</exception>
    public async Task<CreateDraftResult?> Handle(CreateSubmissionDraftCommand request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;

        var target = await _store.FindTargetAsync(request.LinkId, cancellationToken);
        if (target is null) return null;
        if (target.Collection.Status == CollectionStatus.Closed) throw new CollectionClosedException();
        if (await _store.CountEntriesAsync(target.Collection.Id, cancellationToken) >= Collection.MaxEntries) throw new CollectionFullException(); // D-37

        var limits = await _ownerLimits.ForOwnerAsync(target.Collection.OwnerAppUserId, cancellationToken);
        var violation = SubmissionSize.Violation(request.Files.Select(f => f.SizeBytes).ToList(), limits);
        if (violation is not null) throw violation;

        var draftId = Guid.NewGuid();
        var files = new List<DraftFile>(request.Files.Count);
        foreach (var _ in request.Files)
        {
            // Fresh fileId per staged file — the canonical staging path is /staging/{draftId:N}/f/{fileId:N} (TA-3.5).
            var fileId = Guid.NewGuid();
            files.Add(new DraftFile(fileId, _minter.MintDraftUpload(draftId.ToString("n"), fileId.ToString("n"))));
        }

        return new CreateDraftResult(draftId, 7200, files); // 7200 = TA-3.6's 2 h draft-upload TTL in seconds (constant, not a plan limit).
    }
}
