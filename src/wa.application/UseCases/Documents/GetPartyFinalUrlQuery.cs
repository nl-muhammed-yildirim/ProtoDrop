using MediatR;

namespace wa.application.UseCases.Documents;

/// <summary>US-033-02 (TA-4.2, D-40): a party's download of the signed final PDF through the personal link; the token is the permission.</summary>
/// <param name="LinkId">The 8-char public link id of the document.</param>
/// <param name="Token">The personal final-document token from the email.</param>
public sealed record GetPartyFinalUrlQuery(string LinkId, string Token) : IRequest<DocumentFinalUrlResult?>;
