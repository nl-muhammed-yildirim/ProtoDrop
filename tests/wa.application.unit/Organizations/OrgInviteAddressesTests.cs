using System.Text;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-02 (F-TRF-002-5 rules): the invite list parser. <c>OrgInviteAddresses</c> is internal, so it is exercised through <see cref="InviteOrgMemberHandler"/>.</summary>
public class OrgInviteAddressesTests
{
    private static readonly Guid Org = Guid.NewGuid();
    private static readonly Guid Caller = Guid.NewGuid();

    private readonly StubMemberStore _store = new();
    private readonly CapturingPublisher _events = new();

    private Task<InviteOrgMemberResult> Run(string? emails) =>
        new InviteOrgMemberHandler(
            _store,
            new StubUsers(new AppUser { Id = Caller, Email = "boss@example.com" }),
            new StubPlanForOrg(25),
            _events,
            new WaTelemetryReporter(new RecordingLogger(), Encoding.UTF8.GetBytes("unit-test-key")),
            new ManualTimeProvider(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero)))
        .Handle(new InviteOrgMemberCommand(Org, Caller, emails, null), CancellationToken.None);

    [Theory]
    [InlineData("a@example.com,b@example.com")]
    [InlineData("a@example.com;b@example.com")]
    [InlineData("a@example.com\nb@example.com")]
    [InlineData("a@example.com\r\nb@example.com")]
    [InlineData("  a@example.com   b@example.com  ")]
    public async Task Splits_OnCommaSemicolonNewlineAndWhitespace(string raw)
    {
        var result = await Run(raw);

        Assert.Equal(["a@example.com", "b@example.com"], result.Invites.Select(i => i.Email));
    }

    [Fact]
    public async Task Lowercases_AndDeDuplicates_FirstSeenOrder()
    {
        var result = await Run("Zed@Example.com, a@example.com, ZED@example.com");

        Assert.Equal(["zed@example.com", "a@example.com"], result.Invites.Select(i => i.Email));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" , ; ")]
    [InlineData("not-an-email")]
    [InlineData("a@example.com, broken")]
    [InlineData("Name <a@example.com>")]
    public async Task EmptyOrInvalid_RefusesTheWholeList_AndWritesNothing(string? raw)
    {
        await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(raw));

        Assert.Null(_store.Batch);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task AddressOverMaxLength_IsInvalid()
    {
        var tooLong = new string('a', CollectionEntry.SenderEmailMaxLength) + "@example.com";

        await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(tooLong));
    }
}
