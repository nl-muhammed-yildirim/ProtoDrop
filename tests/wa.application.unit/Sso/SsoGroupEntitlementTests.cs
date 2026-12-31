using wa.application.UseCases.Sso;

namespace wa.application.unit.Sso;

/// <summary>US-038-05 (FR-038-4): the required-group check.</summary>
public class SsoGroupEntitlementTests
{
    private static OidcIdentity Identity(IReadOnlyList<string>? groups, bool overage = false) =>
        new("sub-1", "ada@contoso.com", null, null, null, false) { Groups = groups, GroupsOverage = overage };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoRequiredGroup_Allows_EvenWithoutClaim(string? required) =>
        Assert.Null(SsoGroupEntitlement.Check(required, Identity(null)));

    [Fact]
    public void NoRequiredGroup_Allows_EvenOnOverage() =>
        Assert.Null(SsoGroupEntitlement.Check(null, Identity(null, overage: true)));

    [Theory]
    [InlineData("ProtoDrop-Users")]
    [InlineData("protodrop-USERS")]
    public void ExactOrCaseDifferingMatch_Allows(string value) =>
        Assert.Null(SsoGroupEntitlement.Check("ProtoDrop-Users", Identity([value])));

    [Fact]
    public void OneOfMany_Allows() =>
        Assert.Null(SsoGroupEntitlement.Check("b", Identity(["a", "b", "c"])));

    [Fact]
    public void OtherGroup_IsNoMatch() =>
        Assert.Equal(SsoGroupDenial.NoMatch, SsoGroupEntitlement.Check("b", Identity(["a"])));

    [Fact]
    public void EmptyList_IsNoMatch() =>
        Assert.Equal(SsoGroupDenial.NoMatch, SsoGroupEntitlement.Check("b", Identity([])));

    [Fact]
    public void NullClaim_IsClaimMissing() =>
        Assert.Equal(SsoGroupDenial.ClaimMissing, SsoGroupEntitlement.Check("b", Identity(null)));

    [Fact]
    public void Overage_IsOverage() =>
        Assert.Equal(SsoGroupDenial.Overage, SsoGroupEntitlement.Check("b", Identity(null, overage: true)));

    [Theory]
    [InlineData(SsoGroupDenial.ClaimMissing, "claim_missing")]
    [InlineData(SsoGroupDenial.Overage, "overage")]
    [InlineData(SsoGroupDenial.NoMatch, "no_match")]
    public void AuditReason_Maps(SsoGroupDenial denial, string expected) =>
        Assert.Equal(expected, SsoGroupEntitlement.AuditReason(denial));
}
