namespace wa.domain;

/// <summary>Closed set of <see cref="OrgMember.Role"/> values (F-ENT-003). Byte constants so they compare with the raw column property.</summary>
public static class OrgMemberRole
{
    /// <summary>A regular member (stored as 0).</summary>
    public const byte Member = 0;
    /// <summary>An organization administrator (stored as 1).</summary>
    public const byte OrgAdmin = 1;

    /// <summary>Parses a wire name; the match is exact and case-sensitive.</summary>
    /// <param name="wire">The wire value, <c>member</c> or <c>orgAdmin</c>.</param>
    /// <param name="role">The stored role byte when the parse succeeds.</param>
    /// <returns><see langword="true"/> when <paramref name="wire"/> names a role.</returns>
    public static bool TryParse(string? wire, out byte role)
    {
        switch (wire)
        {
            case "member": role = Member; return true;
            case "orgAdmin": role = OrgAdmin; return true;
            default: role = 0; return false;
        }
    }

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
