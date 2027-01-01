namespace wa.domain.Scim;

/// <summary>Closed set of <see cref="ScimUser.Ownership"/> values (D-50, D-52, D-55). Byte constants so they compare with the raw column.</summary>
public static class ScimOwnership
{
    /// <summary>This organization's SCIM created the account; it may deprovision and rename it (stored as 1).</summary>
    public const byte Created = 1;

    /// <summary>The email belongs to an account this SCIM did not create and that is not a member; the resource is stored only (stored as 2).</summary>
    public const byte Pending = 2;

    /// <summary>The resource points at an account the organization does not control; SCIM can only end this organization's membership and SSO link (stored as 3).</summary>
    public const byte Linked = 3;
}
