using Xunit;

namespace wa.domain.unit;

/// <summary>T-038-01 (D5): Entra tenant and client id normalization.</summary>
public class IdpIdentifiersTests
{
    [Theory]
    [InlineData("{ABCDEF01-2345-6789-ABCD-EF0123456789}", "abcdef01-2345-6789-abcd-ef0123456789")]
    [InlineData("ABCDEF01-2345-6789-ABCD-EF0123456789", "abcdef01-2345-6789-abcd-ef0123456789")]
    [InlineData("admin@Contoso.com", "contoso.com")]
    [InlineData("@contoso.com", "contoso.com")]
    [InlineData("  contoso.onmicrosoft.com ", "contoso.onmicrosoft.com")]
    public void Tenant_IsNormalized(string input, string expected)
    {
        Assert.True(IdpIdentifiers.TryNormalizeTenantId(input, out var tenant));
        Assert.Equal(expected, tenant);
    }

    [Theory]
    [InlineData("common")]
    [InlineData("organizations")]
    [InlineData("consumers")]
    [InlineData("foo")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("bad_label.com")]
    [InlineData("a..com")]
    public void Tenant_IsRejected(string? input)
    {
        Assert.False(IdpIdentifiers.TryNormalizeTenantId(input, out var tenant));
        Assert.Equal(string.Empty, tenant);
    }

    [Fact]
    public void Tenant_LongerThanColumn_IsRejected()
    {
        var input = new string('a', 61) + ".com"; // 65 chars
        Assert.Equal(65, input.Length);
        Assert.False(IdpIdentifiers.TryNormalizeTenantId(input, out _));
    }

    [Fact]
    public void Client_GuidIsNormalized()
    {
        Assert.True(IdpIdentifiers.TryNormalizeClientId(" {ABCDEF01-2345-6789-ABCD-EF0123456789} ", out var client));
        Assert.Equal("abcdef01-2345-6789-abcd-ef0123456789", client);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    [InlineData(null)]
    public void Client_NonGuid_IsRejected(string? input) => Assert.False(IdpIdentifiers.TryNormalizeClientId(input, out _));
}
