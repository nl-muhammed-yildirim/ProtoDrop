namespace wa.domain;

/// <summary>Closed set of <see cref="OrgMember.Role"/> values (F-ENT-003). Byte constants so they compare with the raw column property.</summary>
public static class OrgMemberRole
{
    /// <summary>A regular member (stored as 0).</summary>
    public const byte Member = 0;
    /// <summary>An organization administrator (stored as 1).</summary>
    public const byte OrgAdmin = 1;

    /// <summary>Wire name of a stored role.</summary>
    /// <param name="role">The stored <see cref="OrgMemberRole"/> byte.</param>
    /// <returns><c>member</c> or <c>orgAdmin</c>.</returns>
    public static string WireName(byte role) => role switch
    {
        Member => "member",
        OrgAdmin => "orgAdmin",
        _ => "unknown",
    };
}
