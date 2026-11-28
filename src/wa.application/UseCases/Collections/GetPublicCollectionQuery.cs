using MediatR;

namespace wa.application.UseCases.Collections;

/// <summary>Anonymous read of a collection by its public link (TA-4.2 #27).</summary>
/// <param name="LinkId">The link text from the URL; may be malformed.</param>
public sealed record GetPublicCollectionQuery(string LinkId) : IRequest<GetPublicCollectionResult?>;
