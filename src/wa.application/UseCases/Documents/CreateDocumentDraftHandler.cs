using MediatR;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-030-01 (TA-8.3, TA-3.6): starts the upload of the PDF. Order: plan gate, one file named <c>.pdf</c>, size limits, then one staging upload URL.
/// Nothing is stored. The PDF content itself is checked at create time, when the staged bytes exist.
/// </summary>
/// <param name="plan">Plan context of the current request.</param>
/// <param name="minter">Mints the staging upload URL.</param>
public sealed class CreateDocumentDraftHandler(IPlanContextAccessor plan, IBlobSasMinter minter)
    : IRequestHandler<CreateDocumentDraftCommand, CreateDocumentDraftResult>
{
    private readonly IPlanContextAccessor _plan = plan;
    private readonly IBlobSasMinter _minter = minter;

    /// <inheritdoc />
    /// <exception cref="DocumentForbiddenException">The plan does not include signing.</exception>
    /// <exception cref="DocumentValidationException">Not exactly one file, or the name does not end in <c>.pdf</c>.</exception>
    /// <exception cref="TransferSizeExceededException">The file exceeds the plan's size limits.</exception>
    public async Task<CreateDocumentDraftResult> Handle(CreateDocumentDraftCommand request, CancellationToken cancellationToken)
    {
        var planContext = await _plan.GetAsync(cancellationToken);
        if (!planContext.Features.Sign)
            throw new DocumentForbiddenException();

        if (request.Files.Count != 1)
            throw DocumentValidationException.ForFileCount();
        var file = request.Files[0];
        if (file.Name is null || !file.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            throw DocumentValidationException.ForNotPdf();

        var violation = SubmissionSize.Violation([file.SizeBytes], planContext.Limits);
        if (violation is not null) throw violation;

        var draftId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var url = _minter.MintDraftUpload(draftId.ToString("n"), fileId.ToString("n"));
        return new CreateDocumentDraftResult(draftId, 7200, [new CreateDocumentDraftFile(fileId, url)]); // 7200 = TA-3.6's 2 h draft-upload TTL in seconds (constant, not a plan limit).
    }
}
