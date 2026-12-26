namespace wa.domain.unit.Organizations;

/// <summary>US-040-02 (EC-040-2): the last-admin rule.</summary>
public class OrgMemberRulesTests
{
    [Theory]
    [InlineData(1, OrgMemberRole.OrgAdmin, (byte)OrgMemberRole.Member, true)] // last admin demoted
    [InlineData(1, OrgMemberRole.OrgAdmin, null, true)] // last admin removed
    [InlineData(2, OrgMemberRole.OrgAdmin, (byte)OrgMemberRole.Member, false)] // another admin remains
    [InlineData(2, OrgMemberRole.OrgAdmin, null, false)]
    [InlineData(1, OrgMemberRole.Member, null, false)] // removing a member never touches the admin count
    [InlineData(1, OrgMemberRole.OrgAdmin, (byte)OrgMemberRole.OrgAdmin, false)] // no change
    public void WouldLeaveNoAdmin(int admins, byte current, byte? next, bool expected) =>
        Assert.Equal(expected, OrgMemberRules.WouldLeaveNoAdmin(admins, current, next));
}
