using System.Text;
using Microsoft.Extensions.Configuration;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Sso;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>T-038-01 (TA-4.2 #46, #73): save, delete and read of the Entra configuration.</summary>
public class IdpConfigHandlerTests
{
    private const string Guid1 = "ABCDEF01-2345-6789-ABCD-EF0123456789";
    private readonly StubMemberStore _members = new();
    private readonly FakeStore _store = new();
    private readonly Guid _orgId = Guid.NewGuid();

    private static WaTelemetryReporter Telemetry() => new(new RecordingLogger(), Encoding.UTF8.GetBytes("k"));

    private Task<IdpConfigSummary> Save(int provider = 0, string? tenant = "contoso.com", string? client = Guid1) =>
        new SaveIdpConfigHandler(_members, _store, Telemetry()).Handle(new SaveIdpConfigCommand(_orgId, Guid.NewGuid(), provider, tenant, client, "203.0.113.7"), CancellationToken.None);

    [Fact]
    public async Task Save_PassesNormalizedValuesAndIpSlot()
    {
        await Save(tenant: "Admin@Contoso.com");

        Assert.Equal("contoso.com", _store.SavedTenant);
        Assert.Equal("abcdef01-2345-6789-abcd-ef0123456789", _store.SavedClient);
        Assert.NotNull(_store.SavedIpHash);
        Assert.NotEqual("203.0.113.7", _store.SavedIpHash);
    }

    private Task<IdpConfigSummary> SetGroup(string? group, string? tenant = null, bool? enforced = null) =>
        new SaveIdpConfigHandler(_members, _store, Telemetry()).Handle(new SaveIdpConfigCommand(_orgId, Guid.NewGuid(), 0, tenant, null, "203.0.113.7") { RequiredGroup = group, Enforced = enforced }, CancellationToken.None);

    [Fact]
    public async Task Group_IsTrimmed_AndStored()
    {
        var r = await SetGroup("  ProtoDrop-Users ");

        Assert.Equal("ProtoDrop-Users", _store.GroupSet);
        Assert.Equal("ProtoDrop-Users", r.RequiredGroup);
    }

    [Fact]
    public async Task Group_WithBackslash_IsStored()
    {
        var r = await SetGroup(@"CONTOSO\ProtoDrop-Users");

        Assert.Equal(@"CONTOSO\ProtoDrop-Users", r.RequiredGroup);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Group_EmptyOrBlank_Clears(string value)
    {
        await SetGroup(value);

        Assert.True(_store.GroupCalled);
        Assert.Null(_store.GroupSet);
    }

    [Fact]
    public async Task Group_WithTenantId_IsValidationOnGroupField()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => SetGroup("g", tenant: "contoso.com"));

        Assert.Equal("requiredGroup", ex.Field);
        Assert.False(_store.GroupCalled);
    }

    [Fact]
    public async Task Group_WithEnforced_IsValidationOnGroupField()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => SetGroup("g", enforced: true));

        Assert.Equal("requiredGroup", ex.Field);
    }

    [Theory]
    [InlineData("Gruppé")]
    public async Task Group_NonAscii_IsValidation(string value)
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => SetGroup(value));

        Assert.Equal("requiredGroup", ex.Field);
    }

    [Fact]
    public async Task Group_TooLong_IsValidation()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => SetGroup(new string('a', IdpConfig.RequiredGroupMaxLength + 1)));

        Assert.Equal("requiredGroup", ex.Field);
    }

    [Fact]
    public async Task Group_PlainMember_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => SetGroup("g"));
        Assert.False(_store.GroupCalled);
    }

    [Fact]
    public async Task Group_NoConfigRow_IsNotFound()
    {
        _store.HasRow = false;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => SetGroup("g"));
    }

    [Fact]
    public async Task Save_PlainMember_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Save());
        Assert.Null(_store.SavedTenant);
    }

    [Fact]
    public async Task Save_NotAMember_IsNotFound()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Save());
    }

    [Fact]
    public async Task Save_Saml_IsProviderValidation()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Save(provider: 1));

        Assert.Equal("provider", ex.Field);
    }

    [Theory]
    [InlineData("common", Guid1, "tenantId")]
    [InlineData("contoso.com", "nope", "clientId")]
    public async Task Save_BadIdentifier_IsFieldValidation(string tenant, string client, string field)
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Save(tenant: tenant, client: client));

        Assert.Equal(field, ex.Field);
        Assert.Null(_store.SavedTenant);
    }

    [Fact]
    public async Task Delete_NoRow_IsNotFound()
    {
        _store.DeleteResult = false;

        await Assert.ThrowsAsync<OrgNotFoundException>(() =>
            new DeleteIdpConfigHandler(_members, _store, Telemetry()).Handle(new DeleteIdpConfigCommand(_orgId, Guid.NewGuid(), 0, null), CancellationToken.None));
    }

    [Fact]
    public async Task Delete_Row_IsDeleted()
    {
        await new DeleteIdpConfigHandler(_members, _store, Telemetry()).Handle(new DeleteIdpConfigCommand(_orgId, Guid.NewGuid(), 0, null), CancellationToken.None);

        Assert.True(_store.Deleted);
    }

    private Task<IdpConfigSummary> Enforce(bool? enforced, string? tenant = null, string? client = null) =>
        new SaveIdpConfigHandler(_members, _store, Telemetry()).Handle(new SaveIdpConfigCommand(_orgId, Guid.NewGuid(), 0, tenant, client, "203.0.113.7") { Enforced = enforced }, CancellationToken.None);

    [Fact]
    public async Task Enforce_On_SetsEnforced()
    {
        var r = await Enforce(true);

        Assert.True(r.Enforced);
        Assert.True(_store.EnforcedSet);
        Assert.Null(_store.SavedTenant); // partial update: no identifier write
    }

    [Fact]
    public async Task Enforce_Off_IsAlwaysAllowed_EvenWithNoLinkedMember()
    {
        _store.Linked = 0;

        var r = await Enforce(false);

        Assert.False(r.Enforced);
        Assert.False(_store.EnforcedSet);
    }

    [Fact]
    public async Task Enforce_On_ZeroLinkedMembers_IsEnforcedValidation()
    {
        _store.Linked = 0;

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Enforce(true));

        Assert.Equal("enforced", ex.Field);
        Assert.Null(_store.EnforcedSet);
    }

    [Fact]
    public async Task Enforce_WithTenantId_IsEnforcedValidation()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Enforce(true, tenant: "contoso.com"));

        Assert.Equal("enforced", ex.Field);
        Assert.Null(_store.EnforcedSet);
    }

    [Fact]
    public async Task Enforce_NoRow_IsNotFound()
    {
        _store.HasRow = false;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Enforce(true));
        await Assert.ThrowsAsync<OrgNotFoundException>(() => Enforce(false));
    }

    [Fact]
    public async Task Enforce_PlainMember_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Enforce(true));
        Assert.Null(_store.EnforcedSet);
    }

    [Fact]
    public async Task Get_CarriesUnlinkedMemberCount_WithoutAdmins()
    {
        var r = await Get();

        Assert.Equal(3, r.UnlinkedMembers);
        Assert.True(_store.UnlinkedExcludedAdmins);
    }

    private Task<IdpConfigList> Get() =>
        new GetIdpConfigsHandler(_members, new OrgsWithSlug(_orgId), _store, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Wa:Url:Api"] = "https://api.test/" }).Build(), new FakeScimSecretStore(_orgId), TimeProvider.System)
            .Handle(new GetIdpConfigsQuery(_orgId, Guid.NewGuid()), CancellationToken.None);

    [Fact]
    public async Task Get_PlainMember_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(Get);
    }

    [Fact]
    public async Task Get_NotAMember_IsNotFound()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(Get);
    }

    [Fact]
    public async Task Get_Admin_ReturnsItemsAndRedirectUri()
    {
        var r = await Get();

        Assert.Single(r.Items);
        Assert.Equal("https://api.test/api/v1/auth/sso/oidc/acme/callback", r.RedirectUri);
    }

    private sealed class FakeStore : IIdpConfigStore
    {
        public string? SavedTenant { get; private set; }
        public string? SavedClient { get; private set; }
        public string? SavedIpHash { get; private set; }
        public bool DeleteResult { get; set; } = true;
        public bool Deleted { get; private set; }

        public Task<IReadOnlyList<IdpConfigSummary>> ListAsync(Guid orgId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<IdpConfigSummary>>(HasRow ? [new IdpConfigSummary(0, "contoso.com", Guid1.ToLowerInvariant(), false, DateTime.UtcNow)] : []);

        public Task<IdpConfigSummary> SaveAsync(Guid orgId, byte provider, string tenantId, string clientId, Guid actorId, string? ipHash, CancellationToken ct)
        {
            (SavedTenant, SavedClient, SavedIpHash) = (tenantId, clientId, ipHash);
            return Task.FromResult(new IdpConfigSummary(provider, tenantId, clientId, false, DateTime.UtcNow));
        }

        public Task<bool> DeleteAsync(Guid orgId, byte provider, Guid actorId, string? ipHash, CancellationToken ct)
        {
            Deleted = DeleteResult;
            return Task.FromResult(DeleteResult);
        }

        public bool HasRow { get; set; } = true;
        public int Linked { get; set; } = 1;
        public int Unlinked { get; set; } = 3;
        public bool? EnforcedSet { get; private set; }
        public bool? UnlinkedExcludedAdmins { get; private set; }

        public Task<IdpConfigSummary?> SetEnforcedAsync(Guid orgId, byte provider, bool enforced, Guid actorId, string? ipHash, CancellationToken ct)
        {
            EnforcedSet = enforced;
            return Task.FromResult<IdpConfigSummary?>(HasRow ? new IdpConfigSummary(provider, "contoso.com", Guid1.ToLowerInvariant(), enforced, DateTime.UtcNow) : null);
        }

        public string? GroupSet { get; private set; }
        public bool GroupCalled { get; private set; }

        public Task<IdpConfigSummary?> SetRequiredGroupAsync(Guid orgId, byte provider, string? requiredGroup, Guid actorId, string? ipHash, CancellationToken ct)
        {
            (GroupCalled, GroupSet) = (true, requiredGroup);
            return Task.FromResult<IdpConfigSummary?>(HasRow ? new IdpConfigSummary(provider, "contoso.com", Guid1.ToLowerInvariant(), false, DateTime.UtcNow) { RequiredGroup = requiredGroup } : null);
        }

        public Task WriteSsoLoginDeniedAsync(Guid orgId, string? email, string requiredGroup, string reason, string? ipHash, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> CountLinkedMembersAsync(Guid orgId, CancellationToken ct) => Task.FromResult(Linked);

        public Task<int> CountUnlinkedMembersAsync(Guid orgId, bool excludeAdmins, CancellationToken ct)
        {
            UnlinkedExcludedAdmins = excludeAdmins;
            return Task.FromResult(Unlinked);
        }

        public Task<OidcLoginConfig?> FindOidcBySlugAsync(string slug, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class OrgsWithSlug(Guid orgId) : IOrganizationStore
    {
        public Task<OrgCreateOutcome> CreateAsync(OrganizationDraft draft, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlySet<string>> TakenSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<MyOrgSummary>> ListForMemberAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<MyOrgSummary>>([new MyOrgSummary(orgId, "acme", "Acme", "westeurope", "business", OrgMemberRole.OrgAdmin)]);

        public Task<MyOrgSummary?> RenameAsync(OrganizationRename rename, CancellationToken ct) => throw new NotSupportedException();
    }
}
