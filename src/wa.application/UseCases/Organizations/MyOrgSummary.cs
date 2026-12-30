namespace wa.application.UseCases.Organizations;

/// <summary>US-040-01 (TA-4.2 #51): one organization where the caller is an active member.</summary>
/// <param name="Id">The organization id.</param>
/// <param name="Slug">The organization slug.</param>
/// <param name="Name">The organization name.</param>
/// <param name="Region">The data region.</param>
/// <param name="PlanCode">The organization's plan code.</param>
/// <param name="Role">The caller's stored <c>OrgMemberRole</c> byte.</param>
public sealed record MyOrgSummary(Guid Id, string Slug, string Name, string Region, string PlanCode, byte Role);
