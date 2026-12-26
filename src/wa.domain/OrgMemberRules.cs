namespace wa.domain;

/// <summary>US-040-02 (EC-040-2): role-transition rules of an organization.</summary>
public static class OrgMemberRules
{
    /// <summary>True when the change would leave the organization with no active OrgAdmin.</summary>
    /// <param name="activeAdminCount">Active OrgAdmins before the change.</param>
    /// <param name="currentRole">The target's current role.</param>
    /// <param name="newRole">The target's new role; <see langword="null"/> means the member is removed.</param>
    /// <returns><see langword="true"/> when the change must be refused.</returns>
    public static bool WouldLeaveNoAdmin(int activeAdminCount, byte currentRole, byte? newRole) =>
        currentRole == OrgMemberRole.OrgAdmin && activeAdminCount <= 1 && newRole != OrgMemberRole.OrgAdmin;
}
