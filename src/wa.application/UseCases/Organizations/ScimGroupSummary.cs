namespace wa.application.UseCases.Organizations;

/// <summary>One SCIM group as the admin Provisioning card lists it (US-039-02): the name and the number of members. No member identity.</summary>
/// <param name="Name">The group name.</param>
/// <param name="MemberCount">Number of member rows.</param>
public sealed record ScimGroupSummary(string Name, int MemberCount);
