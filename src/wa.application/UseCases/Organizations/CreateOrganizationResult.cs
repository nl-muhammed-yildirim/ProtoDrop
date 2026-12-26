namespace wa.application.UseCases.Organizations;

/// <summary>Result of creating an organization (endpoint 50, 201 body).</summary>
/// <param name="Id">The organization id.</param>
/// <param name="Slug">The stored slug.</param>
/// <param name="Name">The stored (normalized) name.</param>
/// <param name="Region">The stored region wire value.</param>
/// <param name="PlanCode">Code of the organization plan.</param>
/// <param name="Role">Wire name of the creator's role.</param>
/// <param name="GeneralWorkspaceId">Id of the General workspace.</param>
/// <param name="CreatedAtUtc">UTC instant of creation.</param>
public sealed record CreateOrganizationResult(Guid Id, string Slug, string Name, string Region, string PlanCode, string Role, Guid GeneralWorkspaceId, DateTime CreatedAtUtc);
