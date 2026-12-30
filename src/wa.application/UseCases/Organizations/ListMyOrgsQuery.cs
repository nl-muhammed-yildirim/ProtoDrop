using MediatR;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-01 (TA-4.2 #51): lists the organizations where the caller is an active member.</summary>
/// <param name="UserId">The caller.</param>
public sealed record ListMyOrgsQuery(Guid UserId) : IRequest<IReadOnlyList<MyOrgSummary>>;
