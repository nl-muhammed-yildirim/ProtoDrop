namespace wa.application.UseCases.Organizations;

/// <summary>Wire values of the status of a row in the member list (TA-4.2 #52).</summary>
public static class OrgMemberListStatus
{
    /// <summary>An active member (not left).</summary>
    public const string Active = "active";

    /// <summary>An open invite that nobody has accepted yet.</summary>
    public const string Invited = "invited";

    /// <summary>A member who has left or was removed.</summary>
    public const string Left = "left";
}
