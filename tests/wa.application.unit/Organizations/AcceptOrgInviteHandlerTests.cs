using System.Security.Cryptography;
using System.Text;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Organizations;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02: accepting an invite - outcome to result or exception mapping (story ECs: double accept, wrong account; D13).</summary>
public class AcceptOrgInviteHandlerTests
{
    private readonly StubMemberStore _store = new();
    private readonly string _token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private Task<AcceptOrgInviteResult> Run(string? token) =>
        new AcceptOrgInviteHandler(_store, TimeProvider.System).Handle(new AcceptOrgInviteCommand(Guid.NewGuid(), token), CancellationToken.None);

    [Fact]
    public async Task Joined_ReturnsOrgAndMemberRole_AndLooksUpTheHash()
    {
        var result = await Run(_token);

        Assert.Equal(_store.AcceptOrgId, result.OrgId);
        Assert.Equal("member", result.Role);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(_token))), _store.AcceptHash);
    }

    [Theory]
    [InlineData(OrgAcceptOutcome.NotFound)]
    [InlineData(OrgAcceptOutcome.Expired)]
    public async Task UnknownOrExpired_IsLinkExpired(OrgAcceptOutcome outcome)
    {
        _store.AcceptOutcome = outcome;

        await Assert.ThrowsAsync<LinkExpiredException>(() => Run(_token));
    }

    [Fact]
    public async Task AlreadyRedeemed_Throws()
    {
        _store.AcceptOutcome = OrgAcceptOutcome.AlreadyRedeemed;

        await Assert.ThrowsAsync<OrgInviteRedeemedException>(() => Run(_token));
    }

    [Fact]
    public async Task EmailMismatch_IsForbidden()
    {
        _store.AcceptOutcome = OrgAcceptOutcome.EmailMismatch;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run(_token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!!!")]
    public async Task MalformedToken_ThrowsValidation_WithoutTouchingTheStore(string? token)
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(token));

        Assert.Equal("token", ex.Field);
        Assert.Null(_store.AcceptHash);
    }
}
