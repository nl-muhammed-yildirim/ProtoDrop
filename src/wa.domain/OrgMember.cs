using wa.domain.Privacy;

namespace wa.domain;

/// <summary>A user's membership in an organization (F-ENT-003). TA-3.2 addition: dbo.OrgMember, key (OrganizationId, AppUserId).</summary>
public class OrgMember
{
    /// <summary>Maximum length of <see cref="InvitedByEmail"/>.</summary>
    public const int InvitedByEmailMaxLength = 320;

    /// <summary>The organization.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>The member.</summary>
    public Guid AppUserId { get; set; }

    /// <summary>See <see cref="OrgMemberRole"/>.</summary>
    public byte Role { get; set; }

    /// <summary>Email of the inviting admin; null for the creator. PII (TA-9.4).</summary>
    [Pii]
    public string? InvitedByEmail { get; set; }

    /// <summary>UTC instant the member joined.</summary>
    public DateTime? JoinedAtUtc { get; set; }

    /// <summary>UTC instant the member left; null while active.</summary>
    public DateTime? LeftAtUtc { get; set; }

    /// <summary>US-043-03 (FR-043-2): the member's workspace; null = the General workspace.</summary>
    public Guid? WorkspaceId { get; set; }
}
