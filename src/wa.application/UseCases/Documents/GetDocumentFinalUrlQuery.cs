using MediatR;

namespace wa.application.UseCases.Documents;

/// <summary>US-033-01 (TA-4.2): the owner's download of the signed final PDF.</summary>
/// <param name="UserId">Id of the signed-in user; must own the document.</param>
/// <param name="Id">The document id as sent by the client.</param>
public sealed record GetDocumentFinalUrlQuery(Guid UserId, string? Id) : IRequest<DocumentFinalUrlResult?>;

/// <summary>How a final-document lookup ended.</summary>
public enum DocumentFinalState
{
    /// <summary>The file exists; a read URL is returned.</summary>
    Ok,

    /// <summary>The file is not there yet; the trigger was fired and the caller polls.</summary>
    Generating,

    /// <summary>The blob store answered 503.</summary>
    StorageUnavailable,

    /// <summary>The document was completed and then deleted after retention (EC-033-3).</summary>
    Expired,
}

/// <summary>Result of <see cref="GetDocumentFinalUrlQuery"/>.</summary>
/// <param name="State">How the lookup ended.</param>
/// <param name="Url">The 30-minute read URL for <see cref="DocumentFinalState.Ok"/>.</param>
/// <param name="PollAfterSec">Seconds to wait before polling for <see cref="DocumentFinalState.Generating"/>.</param>
public sealed record DocumentFinalUrlResult(DocumentFinalState State, Uri? Url = null, int? PollAfterSec = null);
