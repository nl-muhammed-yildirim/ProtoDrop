using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Collections;

/// <summary>POST /api/v1/public/collections/{linkId}/submissions/draft request body (TA-4.2 #28): the staged-file selection.</summary>
public sealed class CreateSubmissionDraftRequest
{
    /// <summary>Name, size and content type of every file the contributor selected; null or empty when the collection does not require files.</summary>
    public List<CreateDraftFile>? Files { get; set; }
}
