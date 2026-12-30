using System.Text;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>T-040-01-04: rename the organization (TA-4.2 #58): OrgAdmin only, region refused, create name rule.</summary>
public class UpdateOrganizationHandlerTests
{
    private readonly StubMemberStore _members = new();
    private readonly StubOrgStore _store = new();

    private Task<MyOrgSummary> Run(string? name, bool hasRegion = false) =>
        new UpdateOrganizationHandler(_members, _store, new WaTelemetryReporter(new RecordingLogger(), Encoding.UTF8.GetBytes("k")))
            .Handle(new UpdateOrganizationCommand(Guid.NewGuid(), Guid.NewGuid(), name, hasRegion, "203.0.113.7"), CancellationToken.None);

    [Fact]
    public async Task Admin_ValidName_IsNormalizedAndPassedToTheStore()
    {
        var result = await Run("  Acme\r\nLabs 🚀  ");

        Assert.NotNull(_store.Last);
        Assert.Equal("Acme Labs 🚀", _store.Last.Name);
        Assert.NotNull(_store.Last.IpHash);
        Assert.NotEqual("203.0.113.7", _store.Last.IpHash);
        Assert.Equal("Acme Labs 🚀", result.Name);
    }

    [Fact]
    public async Task Member_Throws403_StoreNotCalled()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run("New name", hasRegion: true));

        Assert.Null(_store.Last);
    }

    [Fact]
    public async Task NotAMember_Throws404()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Run("New name"));
    }

    [Theory]
    [InlineData("New name")]
    [InlineData(null)]
    public async Task Region_Throws409_StoreNotCalled(string? name)
    {
        await Assert.ThrowsAsync<OrgResidencyImmutableException>(() => Run(name, hasRegion: true));

        Assert.Null(_store.Last);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("\r\n")]
    [InlineData("TOO_LONG")]
    public async Task InvalidName_Throws400_OnNameField(string? name)
    {
        if (name == "TOO_LONG") name = new string('a', Organization.NameMaxLength + 1);

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(name));

        Assert.Equal("name", ex.Field);
        Assert.Null(_store.Last);
    }

    [Fact]
    public async Task NameAtMaxLength_IsAccepted()
    {
        var name = new string('a', Organization.NameMaxLength);

        var result = await Run(name);

        Assert.Equal(name, result.Name);
    }

    [Fact]
    public async Task StoreReturnsNull_Throws404()
    {
        _store.Result = null;
        _store.ReturnNull = true;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Run("New name"));
    }

    [Fact]
    public async Task NullRequest_Throws()
    {
        var handler = new UpdateOrganizationHandler(_members, _store, new WaTelemetryReporter(new RecordingLogger(), Encoding.UTF8.GetBytes("k")));

        await Assert.ThrowsAsync<ArgumentNullException>(() => handler.Handle(null!, CancellationToken.None));
    }

    private sealed class StubOrgStore : IOrganizationStore
    {
        public OrganizationRename? Last { get; private set; }
        public MyOrgSummary? Result { get; set; }
        public bool ReturnNull { get; set; }

        public Task<OrgCreateOutcome> CreateAsync(OrganizationDraft draft, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlySet<string>> TakenSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<MyOrgSummary>> ListForMemberAsync(Guid userId, CancellationToken ct) => throw new NotSupportedException();

        public Task<MyOrgSummary?> RenameAsync(OrganizationRename rename, CancellationToken ct)
        {
            Last = rename;
            if (ReturnNull) return Task.FromResult<MyOrgSummary?>(null);
            return Task.FromResult<MyOrgSummary?>(Result ?? new MyOrgSummary(rename.OrgId, "acme", rename.Name, Organization.DefaultRegion, "business", OrgMemberRole.OrgAdmin));
        }
    }
}
