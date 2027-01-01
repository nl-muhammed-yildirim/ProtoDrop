namespace wa.domain.Scim;

/// <summary>US-039-02 (D-56): one member of a SCIM group. The member is a SCIM user resource, not an account. TA-3.2: dbo.ScimGroupMember.</summary>
public class ScimGroupMember
{
    /// <summary>The group; part of the primary key.</summary>
    public Guid ScimGroupId { get; set; }

    /// <summary>The SCIM user resource; part of the primary key.</summary>
    public Guid ScimUserId { get; set; }
}
