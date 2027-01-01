using MediatR;

namespace wa.application.UseCases.Scim;

/// <summary>Lists SCIM users (US-039-01, FR-039-7).</summary>
/// <param name="OrgId">The authenticated organization.</param>
/// <param name="Filter">The optional filter.</param>
/// <param name="StartIndex">1-based index of the first resource; values below 1 count as 1.</param>
/// <param name="Count">Page size; clamped to the protocol maximum.</param>
public sealed record ScimListUsersQuery(Guid OrgId, ScimUserFilter? Filter, int StartIndex, int Count) : IRequest<ScimUserPage>;
